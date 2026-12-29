#!/usr/bin/env python3
"""Reject stale managed/AOT identities in a physical-device Mono iOS app bundle.

Managed MVIDs come from the PE CLI metadata Module row, not the first GUID slot.
AOT support is deliberately limited to the external Mono image table observed in
the .NET 8 iOS bundles: aligned uint32 count, then name/MVID/culture/public-key-
token C strings, zero padding to eight-byte alignment, and five uint32 words
(assembly flags and the four-part version).
The private format has no standalone magic/version header. We require exactly
one structurally valid table containing the file's own module. Managed modules
start with themselves or System.Private.CoreLib; the generated aot-instances
module has no fixed dependency order. We fail closed
on unknown or ambiguous layouts. This checks dependency identity consistency,
not native code correctness, signatures, or successful device execution.
"""

import argparse
from pathlib import Path
import re
import struct
import uuid


class AuditError(ValueError):
    """Malformed input or unsupported metadata layout; never a successful audit."""


def _slice(data, offset, size):
    if offset < 0 or size < 0 or offset + size > len(data):
        raise AuditError('truncated or out-of-bounds metadata')
    return data[offset:offset + size]


def _unpack(fmt, data, offset):
    return struct.unpack(fmt, _slice(data, offset, struct.calcsize(fmt)))


def _cstring(data, offset, maximum=1024):
    end = data.find(b'\0', offset, min(len(data), offset + maximum + 1))
    if offset < 0 or end < 0:
        raise AuditError('missing or oversized metadata string')
    try:
        return data[offset:end].decode('ascii'), end + 1
    except UnicodeDecodeError as error:
        raise AuditError('unsupported non-ASCII metadata string') from error


def managed_mvid(data):
    """Read a single-module ECMA-335 PE32/PE32+ Module.Mvid GUID."""
    if _slice(data, 0, 2) != b'MZ':
        raise AuditError('not a managed PE image: missing DOS header')
    pe, = _unpack('<I', data, 0x3c)
    if _slice(data, pe, 4) != b'PE\0\0':
        raise AuditError('invalid PE signature')
    sections, = _unpack('<H', data, pe + 6)
    optional_size, = _unpack('<H', data, pe + 20)
    optional = pe + 24
    magic, = _unpack('<H', data, optional)
    directory_offset = {0x10b: 96, 0x20b: 112}.get(magic)
    if directory_offset is None or optional_size < directory_offset + 15 * 8:
        raise AuditError('unsupported PE optional header')
    directories, = _unpack('<I', data, optional + directory_offset - 4)
    if directories < 15:
        raise AuditError('missing CLI data directory')
    section_table = optional + optional_size
    if not 1 <= sections <= 96:
        raise AuditError('invalid PE section count')
    _slice(data, section_table, sections * 40)

    def rva_offset(rva, size):
        for i in range(sections):
            _, address, raw_size, raw = _unpack('<IIII', data, section_table + i * 40 + 8)
            if address <= rva and rva - address + size <= raw_size:
                offset = raw + rva - address
                _slice(data, offset, size)
                return offset
        raise AuditError('CLI RVA is not backed by a PE section')

    cli_rva, cli_size = _unpack('<II', data, optional + directory_offset + 14 * 8)
    if cli_size < 72:
        raise AuditError('missing or truncated CLI header')
    cli = rva_offset(cli_rva, 72)
    metadata_rva, metadata_size = _unpack('<II', data, cli + 8)
    metadata = _slice(data, rva_offset(metadata_rva, metadata_size), metadata_size)
    if _slice(metadata, 0, 4) != b'BSJB':
        raise AuditError('missing CLI metadata signature')
    version_length, = _unpack('<I', metadata, 12)
    position = (16 + version_length + 3) & ~3
    stream_count, = _unpack('<H', metadata, position + 2)
    position += 4
    if not 1 <= stream_count <= 64:
        raise AuditError('invalid metadata stream count')
    streams = {}
    for _ in range(stream_count):
        offset, size = _unpack('<II', metadata, position)
        name, end = _cstring(metadata, position + 8, 32)
        position = (end + 3) & ~3
        if name in streams:
            raise AuditError('duplicate metadata stream')
        streams[name] = _slice(metadata, offset, size)
    if '#GUID' not in streams or ('#~' in streams) == ('#-' in streams):
        raise AuditError('missing GUID heap or ambiguous/missing metadata tables')
    tables = streams.get('#~', streams.get('#-'))
    heap_sizes = _slice(tables, 6, 1)[0]
    valid, = _unpack('<Q', tables, 8)
    if not valid & 1:
        raise AuditError('missing Module metadata table')
    position = 24
    module_rows = None
    for table in range(64):
        if valid & (1 << table):
            rows, = _unpack('<I', tables, position)
            position += 4
            if table == 0:
                module_rows = rows
    if module_rows != 1:
        raise AuditError('expected exactly one Module row')
    if heap_sizes & 0x40:  # ExtraData follows the row-count array in this variant.
        position += 4
    string_width = 4 if heap_sizes & 1 else 2
    guid_width = 4 if heap_sizes & 2 else 2
    _slice(tables, position, 2 + string_width + 3 * guid_width)
    mvid_index, = _unpack('<I' if guid_width == 4 else '<H', tables, position + 2 + string_width)
    if mvid_index == 0:
        raise AuditError('Module MVID is absent')
    guid = _slice(streams['#GUID'], (mvid_index - 1) * 16, 16)
    if guid == bytes(16):
        raise AuditError('Module MVID is zero')
    return str(uuid.UUID(bytes_le=bytes(guid))).upper()


_NAME = re.compile(r'[A-Za-z0-9_.+\-]+\Z')
_GUID = re.compile(r'[0-9A-Fa-f]{8}(?:-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}\Z')
_PAIR_START = re.compile(rb'[A-Za-z0-9_.+\-]+\x00[0-9A-Fa-f]{8}-[0-9A-Fa-f-]{27}\x00')


def aot_identities(data, module):
    """Find and validate the supported counted Mono AOT image identity table."""
    candidates = []
    for match in _PAIR_START.finditer(data):
        start = match.start() - 4
        if start < 0 or start % 4:
            continue
        count, = _unpack('<I', data, start)
        if not 1 <= count <= 4096:
            continue
        position = start + 4
        first, _ = _cstring(data, position)
        # Mono's generated generic-instantiation module is native-only: its
        # first dependency changes with the instantiated generic method set.
        # Its table still requires every structural and identity check below.
        if module != 'aot-instances' and first not in (module, 'System.Private.CoreLib'):
            continue
        pairs = {}
        version_words = set()
        try:
            for _ in range(count):
                name, position = _cstring(data, position)
                guid, position = _cstring(data, position, 36)
                _, position = _cstring(data, position)  # Culture, including the empty neutral culture.
                token, position = _cstring(data, position, 16)
                if not _NAME.fullmatch(name) or not _GUID.fullmatch(guid):
                    raise AuditError('invalid AOT image name or GUID')
                if token and not re.fullmatch(r'[0-9A-Fa-f]{16}', token):
                    raise AuditError('invalid AOT public-key token')
                if name in pairs:
                    raise AuditError('duplicate AOT image identity')
                aligned = (position + 7) & ~7
                if any(_slice(data, position, aligned - position)):
                    raise AuditError('nonzero AOT alignment padding')
                _slice(data, aligned, 20)
                version_words.update(range(aligned + 4, aligned + 20, 4))
                position = aligned + 20
                pairs[name] = guid.upper()
            if _PAIR_START.match(data, position):
                raise AuditError('AOT image table count omits a following identity')
            if module in pairs:
                candidates.append((start, position, pairs, version_words))
        except AuditError:
            continue
    # A version word may coincidentally equal the remaining row count. Such a
    # candidate starts inside a proven record and covers exactly its suffix;
    # it cannot be an independent table. Keep disjoint/overlapping ambiguity
    # errors and all identity/count/padding validation intact.
    candidates = [candidate for candidate in candidates if not any(
        candidate[0] in outer[3] and candidate[1] == outer[1]
        and candidate[0] > outer[0] and candidate[2].items() <= outer[2].items()
        for outer in candidates if outer is not candidate)]
    if len(candidates) != 1:
        raise AuditError(f'unsupported, malformed or ambiguous Mono AOT image table for {module} '
                         f'(valid tables containing module: {len(candidates)})')
    return candidates[0][2]


def audit(app):
    """Return actionable errors; an empty list means identity consistency passed."""
    app = Path(app)
    errors = []
    managed = {}
    dlls = sorted(app.glob('*.dll'))
    aot_files = sorted(app.glob('*.aotdata.arm64'))
    if not dlls or not aot_files:
        return ['Audit error: expected managed DLLs and external arm64 Mono AOT data in app bundle']
    for path in dlls:
        try:
            managed[path.stem] = managed_mvid(path.read_bytes())
        except (AuditError, OSError) as error:
            errors.append(f'Audit error: {path.name}: {error}')
    modules = {path.name.removesuffix('.aotdata.arm64') for path in aot_files}
    for path in dlls:
        if path.stem.startswith('OpenRA.') and path.stem not in modules:
            errors.append(f'{path.name}: missing AOT data for first-party assembly')
    for path in aot_files:
        module = path.name.removesuffix('.aotdata.arm64')
        try:
            identities = aot_identities(path.read_bytes(), module)
        except (AuditError, OSError) as error:
            errors.append(f'Audit error: {path.name}: {error}')
            continue
        for name, expected in identities.items():
            if name == 'aot-instances':  # Mono-generated native generic-instantiation module, no managed DLL.
                continue
            if name not in managed:
                errors.append(f'{path.name}: missing managed assembly {name} (or its metadata failed validation)')
            elif managed[name] != expected:
                errors.append(f'{path.name}: identity mismatch for {name}: AOT expects {expected}, '
                              f'bundled managed MVID is {managed[name]}; rebuild dependent AOT outputs')
    return errors


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('app_bundle', type=Path)
    args = parser.parse_args()
    errors = audit(args.app_bundle)
    for error in errors:
        print(error)
    if not errors:
        print('iOS AOT identity audit passed (managed MVIDs match supported Mono AOT image tables)')
    return int(bool(errors))


if __name__ == '__main__':
    raise SystemExit(main())
