from pathlib import Path
import errno
import os
import tempfile
import time
import unittest
from unittest.mock import patch
from types import SimpleNamespace


class FakeTime:
    def __init__(self): self.now=0
    def monotonic(self): return self.now
    def sleep(self, seconds):
        assert 0 < seconds <= .05
        self.now+=seconds


class HidAdapterTests(unittest.TestCase):
    def setUp(self):
        from momentum_control import hidraw
        from momentum_control.models import DongleDevice
        self.adapter_module = hidraw
        self.device = DongleDevice('/dev/hidraw10','/dev/hidraw11','/sys/devices/usb1/1-2','identity')

    def test_unknown_and_foreign_endpoint_denied(self):
        adapter = self.adapter_module.HidAdapter(self.device)
        self.addCleanup(adapter.close)
        with self.assertRaises(RuntimeError):
            adapter.call('write', {'endpoint':99,'data':'AA=='}, time.monotonic()+1, lambda:False)
        with self.assertRaises(RuntimeError):
            adapter.call('open', {'kind':'control','target':9,'timeout_ms':100}, time.monotonic()+1, lambda:False)
        with self.assertRaises(RuntimeError):
            adapter.call('ioctl', {'path':'/etc/passwd'}, time.monotonic()+1, lambda:False)

    def test_single_report_read_bound_and_partial_write(self):
        module = self.adapter_module
        with patch.object(module.select,'select',side_effect=lambda r,w,e,t:(r,w,[])):
            with patch.object(module.os,'read',return_value=b'a'*256):
                with self.assertRaisesRegex(RuntimeError,'report'):
                    module._read(42,time.monotonic()+1,lambda:False)
            with patch.object(module.os,'read',return_value=b'a'*255):
                self.assertEqual(len(module._read(42,time.monotonic()+1,lambda:False)),255)
            with patch.object(module.os,'write',return_value=2):
                with self.assertRaisesRegex(RuntimeError,'Incomplete'):
                    module._write(42,b'abc',time.monotonic()+1,lambda:False)

    def test_feature_uses_one_fixed_ioctl_and_preserves_raw_buffer(self):
        adapter = self.adapter_module.HidAdapter(self.device)
        adapter._lease = SimpleNamespace(close=lambda:None)
        adapter._endpoints[1]=(42,b'descriptor')
        raw = bytes((3,1,2))+bytes(60)
        import base64
        args={'endpoint':1,'data':base64.b64encode(raw).decode(),'timeout_ms':100}
        with patch.object(self.adapter_module.fcntl,'ioctl',return_value=63) as ioctl:
            result=adapter.call('feature',args,time.monotonic()+1,lambda:False)
            self.assertEqual(result,{'written':63})
            self.assertEqual(ioctl.call_args.args[:2],(42,0xc03f4806))
            self.assertEqual(bytes(ioctl.call_args.args[2]),raw)
        with patch.object(self.adapter_module.fcntl,'ioctl',return_value=1):
            with self.assertRaisesRegex(RuntimeError,'feature'):
                adapter.call('feature',args,time.monotonic()+1,lambda:False)
        args['data']=base64.b64encode(b'\x99'*63).decode()
        with patch.object(self.adapter_module.fcntl,'ioctl',return_value=63) as ioctl:
            self.assertEqual(adapter.call('feature',args,time.monotonic()+1,lambda:False),{'written':63})
            self.assertEqual(bytes(ioctl.call_args.args[2]),b'\x99'*63)
        for length in (62,64):
            args['data']=base64.b64encode(b'a'*length).decode()
            with self.subTest(length=length),patch.object(self.adapter_module.fcntl,'ioctl',return_value=63) as ioctl:
                with self.assertRaises(RuntimeError):
                    adapter.call('feature',args,time.monotonic()+1,lambda:False)
                ioctl.assert_not_called()

    def test_instance_observation_reads_devnum_and_node_generation(self):
        with tempfile.TemporaryDirectory() as directory:
            usb=Path(directory)/'usb'; usb.mkdir(); (usb/'devnum').write_text('4')
            device=SimpleNamespace(usb_path=str(usb))
            first=self.adapter_module._usb_instance(device)
            self.assertEqual(first.devnum,4)
            self.assertEqual(first.node,(usb.stat().st_dev,usb.stat().st_ino))
            (usb/'devnum').write_text('5')
            self.assertEqual(self.adapter_module._usb_instance(device).devnum,5)
            (usb/'devnum').write_text('128')
            with self.assertRaises(RuntimeError):
                self.adapter_module._usb_instance(device)

    def test_open_rejects_wrong_vendor_regular_file_and_device_number(self):
        import stat
        import struct
        module=self.adapter_module
        for fault in ('vendor','regular','number','instance'):
            closed=[]; instances=iter((module._USBInstance(4,(1,20),300),module._USBInstance(5 if fault=='instance' else 4,(1,20),300)))
            def ioctl(fd, operation, buffer, mutate):
                number=operation&255
                if number==3: buffer[:]=struct.pack('Ihh',3,0x1234 if fault=='vendor' else 0x3542,0x3001)
                elif number==1: buffer[:]=struct.pack('I',1)
                elif number==2: buffer[4]=0
                return len(buffer)
            with self.subTest(fault=fault), patch.object(module,'discover_dongles',return_value=(self.device,)), patch.object(module,'_usb_instance',side_effect=lambda _:next(instances)), patch.object(module,'_small_text',return_value='240:99' if fault=='number' else '240:11'), patch.object(module.os,'open',return_value=42), patch.object(module.os,'fstat',return_value=SimpleNamespace(st_mode=stat.S_IFREG if fault=='regular' else stat.S_IFCHR,st_rdev=os.makedev(240,11))), patch.object(module.os,'close',side_effect=closed.append), patch.object(module.fcntl,'ioctl',side_effect=ioctl):
                with self.assertRaises(RuntimeError) as raised: module._open(self.device,'upgrade',time.monotonic()+1,lambda:False)
                self.assertEqual(closed,[42])
                self.assertIs(type(raised.exception),module.DongleDisconnectedError if fault=='instance' else module.DongleError)

    def test_permission_error_is_actionable_and_open_flags_deny_symlinks(self):
        module=self.adapter_module
        with patch.object(module,'discover_dongles',return_value=(self.device,)), patch.object(module,'_usb_instance',return_value=module._USBInstance(4,(1,20),300)), patch.object(module.os,'open',side_effect=PermissionError()) as opened, patch.object(module,'time',FakeTime()):
            with self.assertRaisesRegex(RuntimeError,'permission|uaccess') as raised: module._open(self.device,'upgrade',10,lambda:False)
            self.assertIs(type(raised.exception),module.DongleError)
            flags=opened.call_args.args[1]
            self.assertEqual(flags&(os.O_NOFOLLOW|os.O_CLOEXEC|os.O_NONBLOCK),os.O_NOFOLLOW|os.O_CLOEXEC|os.O_NONBLOCK)
        wrong=SimpleNamespace(control_path='/tmp/device',upgrade_path='/tmp/device',usb_path=self.device.usb_path,identity=self.device.identity)
        with patch.object(module,'discover_dongles',return_value=(wrong,)), patch.object(module.os,'open',side_effect=AssertionError('Wrong path')):
            with self.assertRaises(RuntimeError): module._open(wrong,'control',time.monotonic()+1,lambda:False)

    def _open_with_delayed_permission(self, attempts, *, deadline=10, cancelled=lambda clock:False, change=None, number=errno.EACCES):
        import stat
        import struct
        module=self.adapter_module
        clock=FakeTime(); opens=[]; closed=[]; state={'devices':(self.device,),'instance':module._USBInstance(4,(1,20),300)}
        def open_node(*args):
            opens.append(clock.now)
            if len(opens)<=attempts: raise OSError(number,'synthetic')
            state.update(change or {})
            return 42
        def ioctl(fd, operation, buffer, mutate):
            code=operation&255
            if code==3: buffer[:]=struct.pack('Ihh',3,0x3542,0x3001)
            elif code==1: buffer[:]=struct.pack('I',1)
            return len(buffer)
        error=result=None
        with patch.object(module,'time',clock),patch.object(module,'discover_dongles',side_effect=lambda:state['devices']),patch.object(module,'_usb_instance',side_effect=lambda _:state['instance']),patch.object(module,'_small_text',return_value='240:11'),patch.object(module.os,'open',side_effect=open_node),patch.object(module.os,'fstat',return_value=SimpleNamespace(st_mode=stat.S_IFCHR,st_rdev=os.makedev(240,11))),patch.object(module.os,'close',side_effect=closed.append),patch.object(module.fcntl,'ioctl',side_effect=ioctl):
            try: result=module._open(self.device,'upgrade',deadline,lambda:cancelled(clock))
            except module.DongleError as caught: error=caught
        return SimpleNamespace(result=result,error=error,opens=opens,closed=closed,elapsed=clock.now)

    def test_open_waits_briefly_for_device_permission(self):
        for number in (errno.EACCES,errno.EPERM):
            with self.subTest(number=number):
                opened=self._open_with_delayed_permission(3,number=number)
                self.assertIsNone(opened.error); self.assertEqual(opened.result,(42,b'\0'))
                self.assertEqual(len(opened.opens),4); self.assertAlmostEqual(opened.elapsed,.15); self.assertEqual(opened.closed,[])

    def test_permanently_denied_open_keeps_permission_error_after_grace(self):
        module=self.adapter_module
        denied=self._open_with_delayed_permission(1000)
        self.assertIs(type(denied.error),module.DongleError); self.assertRegex(str(denied.error),'permission denied.*uaccess')
        self.assertAlmostEqual(denied.elapsed,2); self.assertGreater(len(denied.opens),30); self.assertLess(len(denied.opens),50)

    def test_permission_wait_honours_cancellation_and_earlier_deadline(self):
        module=self.adapter_module
        stopped=self._open_with_delayed_permission(1000,cancelled=lambda clock:clock.now>=.2)
        self.assertIs(type(stopped.error),module.DongleError); self.assertIn('cancelled',str(stopped.error)); self.assertLessEqual(stopped.elapsed,.25+1e-9)
        expired=self._open_with_delayed_permission(1000,deadline=.33)
        self.assertIs(type(expired.error),module.DongleError); self.assertIn('timed out',str(expired.error)); self.assertAlmostEqual(expired.elapsed,.33)
        self.assertLess(expired.opens[-1],.33)

    def test_device_swapped_during_permission_wait_is_rejected(self):
        from momentum_control.models import DongleDevice
        module=self.adapter_module
        foreign=DongleDevice(self.device.control_path,self.device.upgrade_path,self.device.usb_path,'foreign')
        for change,expected in (({'instance':module._USBInstance(5,(1,21),301)},module.DongleDisconnectedError),({'devices':(foreign,)},module.DongleError),({'devices':()},module.DongleDisconnectedError)):
            with self.subTest(change=change):
                swapped=self._open_with_delayed_permission(3,change=change)
                self.assertIs(type(swapped.error),expected); self.assertIsNone(swapped.result); self.assertEqual(swapped.closed,[42]); self.assertEqual(len(swapped.opens),4)

    def test_session_lock_rejects_concurrent_owner_and_releases(self):
        module=self.adapter_module
        first=module._lock(self.device)
        try:
            with self.assertRaisesRegex(RuntimeError,'busy'): module._lock(self.device)
        finally: first.close()
        module._lock(self.device).close()

    def test_missing_and_changing_instance_are_rejected(self):
        module=self.adapter_module
        with tempfile.TemporaryDirectory() as directory:
            usb=Path(directory)/'usb'; usb.mkdir()
            device=SimpleNamespace(usb_path=str(usb))
            with self.assertRaises(module.DongleDisconnectedError): module._usb_instance(device)
            (usb/'devnum').write_text('4')
            before=SimpleNamespace(st_dev=1,st_ino=20,st_ctime_ns=300)
            after=SimpleNamespace(st_dev=1,st_ino=21,st_ctime_ns=301)
            with patch.object(Path,'stat',side_effect=(before,after)):
                with self.assertRaisesRegex(module.DongleDisconnectedError,'changed'): module._usb_instance(device)

    def test_instance_inspection_only_reports_disappearance_as_disconnect(self):
        module=self.adapter_module
        with tempfile.TemporaryDirectory() as directory:
            device=SimpleNamespace(usb_path=directory)
            for number,expected in ((errno.ENOENT,module.DongleDisconnectedError),(errno.ENODEV,module.DongleDisconnectedError),(errno.EACCES,module.DongleError),(errno.EIO,module.DongleError)):
                with self.subTest(number=number),patch.object(module,'_small_text',side_effect=OSError(number,'synthetic')):
                    with self.assertRaises(module.DongleError) as raised: module._usb_instance(device)
                    self.assertIs(type(raised.exception),expected)
            with patch.object(module,'_small_text',return_value='128'):
                with self.assertRaises(module.DongleError) as raised: module._usb_instance(device)
                self.assertIs(type(raised.exception),module.DongleError)

    def test_open_reports_only_disappearance_as_disconnect(self):
        import stat
        module=self.adapter_module
        instance=module._USBInstance(4,(1,20),300)
        with patch.object(module,'discover_dongles',return_value=(self.device,)),patch.object(module,'_usb_instance',return_value=instance):
            for number,expected in ((errno.ENOENT,module.DongleDisconnectedError),(errno.ENODEV,module.DongleDisconnectedError),(errno.ENXIO,module.DongleDisconnectedError),(errno.EIO,module.DongleDisconnectedError),(errno.EACCES,module.DongleError),(errno.ELOOP,module.DongleError),(errno.EBUSY,module.DongleError)):
                with self.subTest(open=number),patch.object(module.os,'open',side_effect=OSError(number,'synthetic')) as opened,patch.object(module,'time',FakeTime()):
                    with self.assertRaises(module.DongleError) as raised: module._open(self.device,'upgrade',10,lambda:False)
                    if number!=errno.EACCES: opened.assert_called_once()
                    self.assertIs(type(raised.exception),expected)
            for number,expected in ((errno.ENODEV,module.DongleDisconnectedError),(errno.EINVAL,module.DongleError),(errno.EACCES,module.DongleError)):
                closed=[]
                with self.subTest(ioctl=number),patch.object(module.os,'open',return_value=42),patch.object(module.os,'fstat',return_value=SimpleNamespace(st_mode=stat.S_IFCHR,st_rdev=os.makedev(240,11))),patch.object(module,'_small_text',return_value='240:11'),patch.object(module.fcntl,'ioctl',side_effect=OSError(number,'synthetic')),patch.object(module.os,'close',side_effect=closed.append),patch.object(module,'time',FakeTime()) as clock:
                    with self.assertRaises(module.DongleError) as raised: module._open(self.device,'upgrade',10,lambda:False)
                    self.assertIs(type(raised.exception),expected)
                    self.assertEqual(closed,[42]); self.assertEqual(clock.now,0)

    def test_open_distinguishes_vanished_or_moved_from_foreign_device(self):
        from momentum_control.models import DongleDevice
        module=self.adapter_module
        moved=DongleDevice('/dev/hidraw12','/dev/hidraw13',self.device.usb_path,self.device.identity)
        foreign=DongleDevice(self.device.control_path,self.device.upgrade_path,self.device.usb_path,'foreign')
        for present,expected in (((),module.DongleDisconnectedError),((moved,),module.DongleDisconnectedError),((foreign,),module.DongleError)):
            with self.subTest(present=present),patch.object(module,'discover_dongles',return_value=present),patch.object(module.os,'open',side_effect=AssertionError('Unexpected open')):
                with self.assertRaises(module.DongleError) as raised: module._open(self.device,'upgrade',time.monotonic()+1,lambda:False)
                self.assertIs(type(raised.exception),expected)

    def test_observe_and_open_recover_after_disconnect_with_fresh_target(self):
        module=self.adapter_module
        adapter=module.HidAdapter(self.device)
        self.addCleanup(adapter.close)
        adapter._lease=SimpleNamespace(close=lambda:None)
        call=lambda operation,**arguments: adapter.call(operation,dict(arguments,timeout_ms=100),time.monotonic()+1,lambda:False)
        removed=module.DongleDisconnectedError('removed'); instance=module._USBInstance(5,(1,21),301)
        with patch.object(module,'discover_dongles',return_value=(self.device,)),patch.object(module,'_usb_instance',side_effect=(instance,removed,instance,instance)),patch.object(module,'_open',side_effect=(removed,(42,b'descriptor'))),patch.object(module,'_close_fd'):
            first=call('observe')[0]['id']
            with self.assertRaises(module.DongleDisconnectedError): call('observe')
            with self.assertRaises(module.DongleError) as raised: call('open',kind='upgrade',target=first)
            self.assertIs(type(raised.exception),module.DongleError)
            second=call('observe')[0]['id']
            with self.assertRaises(module.DongleDisconnectedError): call('open',kind='upgrade',target=second)
            self.assertEqual(adapter._endpoints,{})
            third=call('observe')[0]['id']
            self.assertEqual(len({first,second,third}),3)
            self.assertEqual(call('open',kind='upgrade',target=third),{'endpoint':1})
            for deadline,cancelled in ((time.monotonic()+1,lambda:True),(time.monotonic()-1,lambda:False)):
                with self.assertRaises(module.DongleError) as raised: adapter.call('observe',{'timeout_ms':100},deadline,cancelled)
                self.assertIs(type(raised.exception),module.DongleError)

    def test_blocked_fixed_ioctl_retains_fd_until_cancelled_call_returns(self):
        import base64
        import threading
        module=self.adapter_module
        adapter=module.HidAdapter(self.device)
        released=[]; entered=threading.Event(); unblock=threading.Event(); cancelled=threading.Event(); errors=[]
        adapter._lease=SimpleNamespace(close=lambda:released.append('lease'))
        adapter._endpoints[1]=(42,b'descriptor')
        def ioctl(*args): entered.set(); unblock.wait(2); return 63
        def operate():
            try: adapter.call('feature',dict(endpoint=1,data=base64.b64encode(bytes((3,1,2))+bytes(60)).decode(),timeout_ms=1000),time.monotonic()+1,cancelled.is_set)
            except RuntimeError as error: errors.append(error)
            finally: adapter.close()
        with patch.object(module.fcntl,'ioctl',side_effect=ioctl), patch.object(module.os,'close',side_effect=lambda fd:released.append(fd)):
            thread=threading.Thread(target=operate); thread.start()
            self.assertTrue(entered.wait(1)); cancelled.set()
            self.assertEqual(released,[])
            unblock.set(); thread.join(1)
            self.assertFalse(thread.is_alive()); self.assertEqual(len(errors),1)
            self.assertEqual(released,[42,'lease'])
            adapter.close(); self.assertEqual(released,[42,'lease'])

    def test_sysfs_discovery_groups_interfaces_and_fingerprints_serial(self):
        d=self.adapter_module
        with tempfile.TemporaryDirectory() as temporary:
            base = Path(temporary)
            usb = base / 'devices' / '1-2'
            usb.mkdir(parents=True)
            (usb / 'idVendor').write_text('3542\n')
            (usb / 'idProduct').write_text('3001\n')
            (usb / 'serial').write_text('synthetic-private-serial\n')
            classes = base / 'class'
            classes.mkdir()
            for index, number in ((31, '00'), (42, '01')):
                interface = usb / ('1-2:1.' + str(index))
                interface.mkdir()
                (interface / 'bInterfaceNumber').write_text(number)
                hid = interface / 'synthetic-hid'
                hid.mkdir()
                entry = classes / ('hidraw' + str(index))
                entry.mkdir()
                (entry / 'device').symlink_to(hid)
            with patch.object(d, '_SYSFS', classes):
                devices = d.discover_dongles()
                self.assertEqual(len(devices), 1)
                self.assertEqual((devices[0].control_path, devices[0].upgrade_path), ('/dev/hidraw31', '/dev/hidraw42'))
                self.assertNotIn('synthetic-private-serial', repr(devices))
                small_text = d._small_text
                for name, number in (('idVendor', errno.ENODEV), ('serial', errno.ENODEV), ('idProduct', errno.EACCES)):
                    def fail(path):
                        if path.name == name:
                            raise OSError(number, 'synthetic')
                        return small_text(path)
                    with self.subTest(name=name), patch.object(d, '_small_text', side_effect=fail):
                        if number == errno.ENODEV:
                            self.assertEqual(d.discover_dongles(), ())
                        else:
                            with self.assertRaises(d.DongleError) as raised:
                                d.discover_dongles()
                            self.assertIs(type(raised.exception), d.DongleError)
                (usb / 'serial').unlink()
                self.assertEqual(len(d.discover_dongles()), 1)
                def vanish(path):
                    value = small_text(path)
                    if path.name == 'bInterfaceNumber':
                        (usb / 'idProduct').unlink(missing_ok=True)
                    return value
                with patch.object(d, '_small_text', side_effect=vanish):
                    self.assertEqual(d.discover_dongles(), ())
                (usb / 'idProduct').write_text('3001')
                (usb / 'serial').write_text('replacement')
                self.assertNotEqual(d.discover_dongles()[0].identity, devices[0].identity)
                (usb / 'idProduct').write_text('3002')
                self.assertEqual(d.discover_dongles(), ())
