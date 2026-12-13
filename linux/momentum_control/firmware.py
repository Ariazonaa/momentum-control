from .dongle import _proxy
from .errors import FirmwareError
from .models import UpdatePlan

__all__ = ['FirmwareError', 'UpdatePlan', 'check_for_update']


def check_for_update(device, cancelled=None):
    return _proxy.check(device, cancelled)
