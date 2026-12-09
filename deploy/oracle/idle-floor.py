"""Keeps the server's memory use at a floor, so Oracle never counts the free server as idle.

Oracle reclaims an Always Free server when, over 7 days, its processor, network and memory (Arm servers) all stay under
20% (95th percentile). This process tops the server's memory use up to IDLE_FLOOR_TARGET_PERCENT (default 25) of the
total, and no more: it holds the gap between what everything else uses and the target. As the site's data grows and
everything else uses more, the block shrinks, down to nothing; if it uses less, the block grows again, never past
IDLE_FLOOR_MAX_MB (default 2048) or the container's own memory limit. It checks every IDLE_FLOOR_CHECK_SECONDS
(default 30) and only moves when the gap changed by IDLE_FLOOR_SLACK_MB (default 64) or more, so it is quiet.

The block is written out (not left as zero pages, which the kernel need not back), so it is resident memory; the server
has no swap. A container sees the server's /proc/meminfo, so "everything else" is the whole server minus this block.
Run by the idle-floor service in compose.yml; uses no network and next to no processor.
"""

import os
import time

CHUNK = 16 << 20  # held in 16 MB pieces, each its own allocation, so a shrink returns memory to the server at once


def setting(name, default):
    try:
        return max(0, int(os.environ.get(name, default)))
    except ValueError:
        return default


TARGET_PERCENT = min(setting("IDLE_FLOOR_TARGET_PERCENT", 25), 90)
MAX_BYTES = setting("IDLE_FLOOR_MAX_MB", 2048) << 20
CHECK_SECONDS = max(setting("IDLE_FLOOR_CHECK_SECONDS", 30), 5)
SLACK_BYTES = setting("IDLE_FLOOR_SLACK_MB", 64) << 20
MEMINFO = os.environ.get("IDLE_FLOOR_MEMINFO", "/proc/meminfo")  # a test reads a made-up file instead


def server_memory():
    """(total, available) bytes of the whole server."""
    values = {}
    with open(MEMINFO) as f:
        for line in f:
            key, _, rest = line.partition(":")
            values[key] = int(rest.split()[0]) * 1024
    return values["MemTotal"], values["MemAvailable"]


def container_limit():
    """This container's own memory limit, less room for Python itself; None when it has none."""
    for path in ("/sys/fs/cgroup/memory.max", "/sys/fs/cgroup/memory/memory.limit_in_bytes"):
        try:
            with open(path) as f:
                raw = f.read().strip()
        except OSError:
            continue
        if raw.isdigit() and int(raw) < 1 << 60:
            return max(0, int(raw) - (96 << 20))
    return None


def wanted_bytes(total, available, held, cap):
    """How much to hold so the server's use reaches the target, given what this process holds now."""
    others = max(0, total - available - held)
    want = total * TARGET_PERCENT // 100 - others
    return max(0, min(want, cap)) // CHUNK * CHUNK


def main():
    limit = container_limit()
    cap = MAX_BYTES if limit is None else min(MAX_BYTES, limit)
    chunks = []
    while True:
        total, available = server_memory()
        held = len(chunks) * CHUNK
        want = wanted_bytes(total, available, held, cap)
        if abs(want - held) >= SLACK_BYTES or (want == 0 and held > 0):
            while len(chunks) * CHUNK < want:
                chunks.append(b"k" * CHUNK)
            while len(chunks) * CHUNK > want:
                chunks.pop()
            used = total - available - held + len(chunks) * CHUNK
            print(
                f"idle-floor: holding {len(chunks) * CHUNK >> 20} MB; server at {used * 100 // total}% "
                f"({used >> 20} of {total >> 20} MB, target {TARGET_PERCENT}%)",
                flush=True,
            )
        time.sleep(CHECK_SECONDS)


if __name__ == "__main__":
    main()
