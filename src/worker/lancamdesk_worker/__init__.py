"""LanCamDesk camera worker.

A small, long-running Python process that owns a persistent ``pytapo`` session
and exposes it to the LanCamDesk desktop UI over a JSON Lines protocol on
stdin/stdout. See ``docs/IPC.md`` in the repository root for the protocol.
"""

__version__ = "0.1.0"

#: Version of the stdin/stdout JSON Lines protocol. Bump on breaking changes.
PROTOCOL_VERSION = 1
