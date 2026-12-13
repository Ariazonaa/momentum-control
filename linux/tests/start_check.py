#!/usr/bin/python3
"""Starts the installed app the way a user does and checks that it really runs.

smoke.py replaces discovery and Bluetooth and therefore takes another path through MainWindow.__init__; v1.3.0 passed it and
crashed on every real start (#18). This check replaces nothing: launcher, default services, event loop and control socket are real.
Without Bluetooth the app has to stay open and show an error.
"""
import argparse
import json
import os
from pathlib import Path
import signal
import socket
import subprocess
import tempfile
import time

START_TIMEOUT = 40
STAY_ALIVE = 4


def ask(path):
    """One round trip through the control socket; the reply comes from the UI thread, so the event loop has to run."""
    with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as client:
        client.settimeout(10)
        client.connect(str(path))
        client.sendall(b'{"argv": ["status"]}\n')
        with client.makefile('rb') as stream:
            return json.loads(stream.readline())


def check(launcher, arguments):
    with tempfile.TemporaryDirectory(prefix='momentum-start-') as temporary, tempfile.TemporaryFile() as output:
        runtime = Path(temporary) / 'runtime'
        runtime.mkdir(mode=0o700)
        environment = dict(os.environ, XDG_RUNTIME_DIR=str(runtime), XDG_CONFIG_HOME=str(Path(temporary) / 'config'))
        environment.setdefault('QT_QPA_PLATFORM', 'offscreen')
        process = subprocess.Popen([str(launcher), *arguments], env=environment, stdin=subprocess.DEVNULL, stdout=output, stderr=subprocess.STDOUT)

        def fail(reason):
            output.seek(0)
            raise SystemExit(f'{" ".join([launcher.name, *arguments])}: {reason}\n--- output ---\n{output.read().decode(errors="replace")}')

        try:
            deadline = time.monotonic() + START_TIMEOUT
            while True:
                if process.poll() is not None:
                    fail(f'ended during start with code {process.returncode}')
                try:
                    reply = ask(runtime / 'momentum-control/control.sock')
                    break
                except (OSError, ValueError) as error:  # not listening yet
                    if time.monotonic() > deadline:
                        fail(f'did not answer on its control socket: {error}')
                    time.sleep(.1)
            if reply != {'fallback': True}:
                fail(f'unexpected answer without a headset: {reply}')
            time.sleep(STAY_ALIVE)
            if process.poll() is not None:
                fail(f'ended after start with code {process.returncode}')
            output.seek(0)
            if b'Traceback' in output.read():
                fail('reported an unhandled exception')
        finally:
            if process.poll() is None:
                process.send_signal(signal.SIGTERM)
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
    print(f'{" ".join([launcher.name, *arguments])}: starts, answers and keeps running')


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('--launcher', type=Path, default=Path.home() / '.local/bin/momentum-control')
    launcher = parser.parse_args().launcher
    check(launcher, [])
    check(launcher, ['--minimized'])


if __name__ == '__main__':
    main()
