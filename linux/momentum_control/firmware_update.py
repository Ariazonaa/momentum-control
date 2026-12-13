from .dongle import _proxy
from .errors import UpdateError

__all__ = ['UpdateError', 'apply_update']


def apply_update(plan, progress, cancelled=None):
    return _proxy.apply(plan, progress, cancelled)
