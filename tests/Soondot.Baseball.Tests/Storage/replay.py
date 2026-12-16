"""Separate Mono writers/readers; no state input other than the locked directory."""
import errno
import hashlib
import json
import plistlib
from pathlib import Path
import platform
import select
import signal
import subprocess as sp
import sys
import tempfile
import time
import uuid

if not __debug__:
    raise RuntimeError('assertions required')
exe = ['mono', str(Path(sys.argv[1]).resolve())]


def run(*args):
    return sp.check_output([*exe, *map(str, args)], stdin=sp.DEVNULL, timeout=60).splitlines()


def pack(n, body):
    data = n.to_bytes(8, 'big') + body
    return data + hashlib.sha256(data).digest()


def game(body):
    return json.loads(body)['games'][0]


def check(line, n, rows):
    generation, seq, digest, body = line.split(b' ', 3)
    expected = rows[n-1]
    if body != expected:
        previous = game(rows[max(0, n-2)])
        raise AssertionError((n, seq, previous['rngState'], previous['phase'],
                              previous['pitchNo']+1, expected, body))
    assert int(generation) == n and int(seq) == game(expected)['lastSeq']
    assert digest.decode() == pack(n, expected)[-32:].hex()


def fresh(root, a=None, b=None):
    path = root / uuid.uuid4().hex
    path.mkdir()
    for name, raw in [('A', a), ('B', b)]:
        if raw is not None:
            (path / name).write_bytes(raw)
    return path


def replay(root, rows):
    path = fresh(root)
    n = 1
    cuts = []
    for i in range(22):
        lines = run('resume' if i else 'start', path)
        assert len(lines) > 1 if i < 21 else len(lines) == 1
        for j, line in enumerate(lines):
            if j:
                n += 1
            check(line, n, rows)
        g = game(rows[n-1])
        cuts.append(g['lastSeq'])
        assert (path / ('A' if n % 2 else 'B')).read_bytes() == pack(n, rows[n-1])
        if 3 <= i < 20:
            assert g['events'][-1]['type'] == 'halfEnded' and not any(g['bases'])
            assert g['outs'] == g['balls'] == g['strikes'] == 0
        if not i:
            fault(root, rows, 'write', errno.ENOSPC, 'space', path)
    assert n == len(rows) == 278 and cuts[:3] == [13, 15, 17] and cuts[-2:] == [378, 378]
    for seq, player, pitcher in [(28, 'A2', 'BP'), (36, 'A3', 'BR')]:
        prior = next(game(row) for row in reversed(rows) if game(row)['lastSeq'] < seq)
        runner = prior['bases'][2]
        assert (runner['playerId'], runner['responsiblePitcherId']) == (player, pitcher)
        scoring = game(rows[-1])['events'][seq-1]['payload']
        assert scoring['runsAdded'] == 1 and scoring['moves'][0]['playerId'] == player
        assert scoring['moves'][0]['to'] == 4
    print('C1/C2 states=278 readers=21 cuts=', cuts, flush=True)


barriers = 'beforeWrite partial written synced close verified rename renamed durable published ack'.split()


def interrupt(root, rows, stage):
    path = fresh(root, pack(11, rows[10]), pack(12, rows[11]))
    nonce = uuid.uuid4().hex
    trace = []
    with sp.Popen([*exe, 'kill', path, stage, nonce], stdin=sp.DEVNULL,
                  stdout=sp.PIPE, bufsize=0, close_fds=True) as child:
        try:
            assert child.stdout is not None
            deadline = time.monotonic() + 15
            while True:
                line = bytearray()
                while not line.endswith(b'\n'):
                    assert len(line) < 256 and time.monotonic() < deadline
                    assert select.select([child.stdout], [], [], max(0, deadline-time.monotonic()))[0], stage
                    byte = child.stdout.read(1)
                    assert byte, stage
                    line.extend(byte)
                token, pid, point, generation, seq = line.decode().split()
                assert token == nonce and int(pid) == child.pid
                trace.append(point)
                published = 'published' in trace
                assert (int(generation), int(seq)) == ((13, 15) if published else (12, 13))
                if point == stage:
                    break
            assert trace.count('command') == 1 and 'pitch' not in trace
            assert [p for p in trace if p in barriers] == barriers[:barriers.index(stage)+1]
            assert run('inspect', path)[0].startswith(b'busy ')
            child.send_signal(signal.SIGKILL)
            assert child.wait(timeout=10) == -signal.SIGKILL
            assert not child.stdout.read()
        finally:
            if child.poll() is None:
                child.kill()
                child.wait(timeout=10)
    n = 13 if 'renamed' in trace else 12
    check(run('read', path)[0], n, rows)
    assert (path/'B').read_bytes() == pack(12, rows[11])
    print('SIGKILL', stage, 'wait=-9 generation=', n, 'published=', trace.count('published'), 'pitch=0')


def fault(root, rows, stage, code, reason, path=None):
    path = path or fresh(root, pack(11, rows[10]), pack(12, rows[11]))
    other = fresh(root, pack(13, rows[10]))
    lines = run('fault', path, stage, code, reason, other)
    new = stage in ('renamed', 'dirSync', 'durable', 'response')
    announced = stage == 'response'
    uncertain = new or (stage == 'rename' and code == errno.EIO)
    assert lines == [b'command'] + [b'published']*announced + [f'{15 if announced else 13} {uncertain}'.encode()], lines
    assert (path/'B').read_bytes() == pack(12, rows[11])
    assert (path/'A').read_bytes() == (pack(13, rows[12]) if new else pack(11, rows[10]))
    if reason == 'media':
        assert run('inspect', path)[0].startswith(b'media ')
    else:
        check(run('read', path)[0], 13 if new else 12, rows)


def failures(root, rows):
    cases = [('create', errno.EACCES, 'access'), ('create', errno.EPERM, 'access'),
             ('create', errno.EROFS, 'access'), ('write', errno.ENOSPC, 'space'),
             ('partial', errno.EDQUOT, 'space'), ('fileSync', errno.EINVAL, 'syncUnsupported'),
             ('fileSync', errno.EIO, 'media'), ('close', errno.ENOSPC, 'space'),
             ('verify', 0, 'mismatch'), ('read', errno.EIO, 'media'),
             ('rename', errno.EXDEV, 'placement'), ('rename', errno.EIO, 'media'),
             ('dirSync', errno.ENOTSUP, 'syncUnsupported'), ('dirSync', errno.EIO, 'media')]
    for case in cases:
        fault(root, rows, *case)
    for stage in ('renamed', 'durable', 'response'):
        fault(root, rows, stage, errno.ETIMEDOUT, 'io')
    print('faults=', len(cases), 'lost responses=3')


def classifications(root, rows):
    good = pack(12, rows[11])
    other = pack(13, rows[12])
    maximum = 2**64-1
    count = 0

    def inspect(a, b, expected):
        nonlocal count
        path = fresh(root, a, b)
        actual = run('inspect', path)[0].decode().strip()
        assert actual == expected, (expected, actual)
        for name, data in [('A', a), ('B', b)]:
            slot = path / name
            assert not slot.exists() if data is None else slot.read_bytes() == data
        count += 1
        return path

    inspect(None, None, 'missing 0 0')
    inspect(b'', b'cut', 'corrupt 0 0')
    tie = inspect(good, good, 'ok 12 13')
    check(run('tie', tie)[0], 13, rows)
    assert (tie/'A').read_bytes() == good and (tie/'B').read_bytes() == other
    inspect(good, pack(12, rows[12]), 'conflict 0 0')
    inspect(good, None, 'ok 12 13')
    inspect(None, good, 'ok 12 13')
    inspect(other, good, 'ok 13 15')
    inspect(good, other, 'ok 13 15')
    inspect(pack(1, rows[11].ljust(2**24)), None, 'ok 1 13')
    future = {'format': 'match-test', 'formatVersion': 2, 'extra': {str(i): i for i in range(65)}}
    for body in [json.dumps(future).encode(), b'{"saveVersion":1}',
                 rows[11].replace(b'"engineVersion":"1"', b'"engineVersion":"1.1"'),
                 rows[11].replace(b'"rulesVersion":"1"', b'"rulesVersion":"2"')]:
        inspect(good, pack(2, body), 'unsupported 0 0')
        inspect(pack(13, body), good, 'unsupported 0 0')
    for raw in [pack(2, b'{"x":'+b'['*64+b']'*64+b'}'), bytes(2**24+41)]:
        inspect(good, raw, 'tooLarge 0 0')
        inspect(raw, good, 'tooLarge 0 0')
    half = json.loads(rows[12])
    half['games'][0]['events'].pop()
    fk = rows[12].replace(b'"responsiblePitcherId":"BP"', b'"responsiblePitcherId":"XX"')
    assert fk != rows[12]
    for raw, order, n in [(other[:-1], 'unknown', 13), (bytes([1])+other[1:], 'unknown', 13),
                          (pack(0, rows[12]), 'unknown', 13), (pack(2, fk), 'damagedOlder', 13),
                          (pack(14, json.dumps(half).encode()), 'damagedNewer', 15),
                          (pack(12, b'{"format":"match-test","formatVersion":2147483648}'), 'equal', 13),
                          (pack(maximum, fk), 'damagedNewer', None)]:
        for a, b in [(good, raw), (raw, good)]:
            path = inspect(a, b, 'confirmationRequired 0 0 '+order)
            target = fresh(root)
            expected = f'ok {n} 13' if n else 'overflow 0 0'
            assert run('recover', path, target, order) == [expected.encode()]
            if n:
                assert (target/'A').read_bytes() == pack(n, rows[11])
                assert run('recover', path, target, order) == [b'occupied 0 0']
            assert (path/'A').read_bytes() == a and (path/'B').read_bytes() == b
    for name in ('A', 'B'):
        path = fresh(root)
        (path/name).symlink_to('missing')
        (path/('B' if name == 'A' else 'A')).write_bytes(good)
        assert run('inspect', path)[0].startswith(b'io ')
    assert run('race', fresh(root, good)) == [b'race ok']
    nonempty = fresh(root)
    (nonempty/'unrelated').touch()
    assert run('recover', fresh(root, good, b'cut'), nonempty, 'unknown') == [b'occupied 0 0']
    assert run('overflow', fresh(root, pack(maximum, rows[11]))) == [b'overflow']
    assert run('changed', fresh(root, good, pack(11, rows[10]))) == [b'changed']
    for stage in ['A', 'B', 'resumeSync', 'dirSync']:
        path = fresh(root, good, other)
        code = errno.EACCES if len(stage) == 1 else errno.EINVAL
        expected = b'AB access' if len(stage) == 1 else b'ABB syncUnsupported'
        assert run('restartFault', path, stage, code) == [expected]
        assert (path/'A').read_bytes() == good and (path/'B').read_bytes() == other
    print('slot classifications=', count, 'access=2 race=1 restartErrors=4')


def compound(root, rows):
    variant = Path(exe[1]).parent / 'compound' / 'StorageTests.exe'
    a, b = pack(3, rows[12]), pack(2, rows[11])
    for stage in ['write', 'read']:
        path = fresh(root, a, b)
        lines = sp.check_output(['mono', variant, 'compound', path, stage], timeout=60, text=True).splitlines()
        print('compound', stage, lines, flush=True)
        expected = f'{stage} {errno.EIO} media'
        assert lines == [expected + ' seq=15 next=frozen', expected + ' closes=2 markers=1']
        assert not (path/'.media-error').exists()
        assert (path/'A').read_bytes() == a and (path/'B').read_bytes() == b
        # Diagnostic only: absence of a marker cannot clear an external incident.
        assert run('inspect', path)[0].split() == [b'ok', b'3', b'15']


start = time.monotonic()
with tempfile.TemporaryDirectory(dir=Path(exe[1]).parent) as tmp:
    root = Path(tmp)
    if platform.system() == 'Linux':
        fs = sp.check_output(['stat', '-f', '-c', '%T', tmp]).decode().strip()
    else:
        device = sp.check_output(['df', tmp]).decode().splitlines()[1].split()[0]
        fs = plistlib.loads(sp.check_output(['diskutil', 'info', '-plist', device]))['FilesystemType']
    print(platform.system(), platform.release(), platform.machine(), fs, flush=True)
    for repeat in range(3):
        rows = run('control')
        if not repeat:
            compound(root, rows)
            classifications(root, rows)
            failures(root, rows)
            for stage in barriers:
                interrupt(root, rows, stage)
        replay(root, rows)
print('seconds=%.2f' % (time.monotonic()-start))
print('PASS storage C1/C2 x3: 255 pitches, 378 events, 4-5, differences=0')
