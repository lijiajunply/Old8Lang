#!/usr/bin/env python3
"""只读解析 .NET PE/CLI 程序集元数据中的默认策略 marker。

只接受结构完整的 PE32/PE32+ 程序集：读取 CLI 头、#~/#- 表流、Assembly 表与
AssemblyMetadataAttribute 自定义特性的固定参数，不做原始字节字符串扫描。
用法：vm_policy_marker.py --dll <Old8Lang.VirtualMachine.dll>
输出 JSON：assemblyName、marker（缺失为 null）、metadata 来源。任何结构错误非 0 退出。
"""
from __future__ import annotations

import argparse
import json
import struct
import sys
from pathlib import Path

POLICY_KEY = "Old8Lang.VmJitDefaultPolicy"
EXPECTED_ASSEMBLY = "Old8Lang.VirtualMachine"


class MetadataError(ValueError):
    """PE/CLI 元数据不完整或 marker 不唯一。"""


def _need(data: bytes, offset: int, size: int, what: str) -> None:
    if offset < 0 or size < 0 or offset + size > len(data):
        raise MetadataError(f"{what} 越界：offset={offset}, size={size}, file={len(data)}")


def _u16(data: bytes, offset: int, what: str = "") -> int:
    _need(data, offset, 2, what or "uint16")
    return struct.unpack_from("<H", data, offset)[0]


def _u32(data: bytes, offset: int, what: str = "") -> int:
    _need(data, offset, 4, what or "uint32")
    return struct.unpack_from("<I", data, offset)[0]


def _compressed_uint(data: bytes, offset: int, end: int, what: str) -> tuple[int, int]:
    if offset >= end:
        raise MetadataError(f"{what} 压缩整数越界")
    first = data[offset]
    if first & 0x80 == 0:
        return first, 1
    if first & 0xC0 == 0x80:
        if offset + 2 > end:
            raise MetadataError(f"{what} 压缩整数截断")
        return ((first & 0x3F) << 8) | data[offset + 1], 2
    if first & 0xE0 == 0xC0:
        if offset + 4 > end:
            raise MetadataError(f"{what} 压缩整数截断")
        return ((first & 0x1F) << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3], 4
    raise MetadataError(f"{what} 压缩整数前缀非法：0x{first:02x}")


def _compress_count(data: bytes, offset: int, end: int) -> int:
    return _compressed_uint(data, offset, end, "metadata")[0]


def _read_serstring(data: bytes, offset: int, end: int, what: str) -> tuple[str | None, int]:
    if offset >= end:
        raise MetadataError(f"{what} SerString 越界")
    if data[offset] == 0xFF:
        return None, 1
    length, used = _compressed_uint(data, offset, end, what)
    start = offset + used
    if start + length > end:
        raise MetadataError(f"{what} SerString 截断")
    try:
        return data[start:start + length].decode("utf-8"), used + length
    except UnicodeDecodeError as error:
        raise MetadataError(f"{what} SerString 不是 UTF-8：{error}") from error


def _rva_to_offset(sections: list[tuple[int, int, int, int]], rva: int, size: int, what: str) -> int:
    for virtual_address, virtual_size, raw_pointer, raw_size in sections:
        if virtual_address <= rva < virtual_address + max(virtual_size, raw_size):
            delta = rva - virtual_address
            if delta + size > raw_size:
                raise MetadataError(f"{what} 超出节原始数据")
            return raw_pointer + delta
    raise MetadataError(f"{what} RVA 不在任何节内")


def _read_string(strings: bytes, index: int, what: str) -> str:
    if index < 0 or index >= len(strings):
        raise MetadataError(f"{what} 字符串索引越界：{index}")
    end = strings.find(b"\0", index)
    if end < 0:
        raise MetadataError(f"{what} 字符串缺少结束符")
    try:
        return strings[index:end].decode("utf-8")
    except UnicodeDecodeError as error:
        raise MetadataError(f"{what} 字符串不是 UTF-8：{error}") from error


class _Tables:
    """ECMA-335 元数据表流（#~ / #-）的只读视图，足以读取到 Assembly/CustomAttribute 表。"""

    HEAP_STRING, HEAP_GUID, HEAP_BLOB = 1, 2, 4

    def __init__(self, data: bytes, start: int, size: int) -> None:
        self.data = data
        self.start = start
        self.end = start + size
        _need(data, start, size + 24, "#~ 表流")
        if _u32(data, start, "#~ Reserved") != 0:
            raise MetadataError("#~ 保留字段不是 0")
        self.major = data[start + 4]
        self.minor = data[start + 5]
        self.heap_sizes = data[start + 6]
        self.valid = struct.unpack_from("<Q", data, start + 8)[0]
        self.sorted = struct.unpack_from("<Q", data, start + 16)[0]
        cursor = start + 24
        self.rows = [0] * 64
        for table in range(64):
            if self.valid & (1 << table):
                _need(data, cursor, 4, "行数")
                self.rows[table] = _u32(data, cursor, "行数")
                cursor += 4
        self.data_start = cursor
        self.offsets: dict[int, int] = {}
        cursor = self.data_start
        for table in range(33):
            if self.rows[table]:
                self.offsets[table] = cursor
                cursor += self.rows[table] * self.row_size(table)
                if cursor > self.end:
                    raise MetadataError(f"表 0x{table:02x} 超出 #~ 流")
        self.end_of_tables = cursor

    def _size(self, table: int) -> int:
        return 4 if self.rows[table] >= 0x10000 else 2

    def _coded(self, bits: int, tables: tuple[int, ...]) -> int:
        largest = max(self.rows[table] for table in tables)
        return 4 if largest >= (1 << (16 - bits)) else 2

    def row_size(self, table: int) -> int:
        string = 4 if self.heap_sizes & self.HEAP_STRING else 2
        guid = 4 if self.heap_sizes & self.HEAP_GUID else 2
        blob = 4 if self.heap_sizes & self.HEAP_BLOB else 2
        s = self._size
        c = self._coded
        return {
            0x00: lambda: 2 + string + 3 * guid,
            0x01: lambda: c(2, (0x00, 0x1A, 0x23, 0x01)) + string + string,
            0x02: lambda: 4 + string + string + c(2, (0x02, 0x01, 0x1B)) + s(0x04) + s(0x06),
            0x03: lambda: s(0x04),
            0x04: lambda: 2 + string + blob,
            0x05: lambda: s(0x06),
            0x06: lambda: 4 + 2 + 2 + string + blob + s(0x08),
            0x07: lambda: s(0x08),
            0x08: lambda: 2 + 2 + string,
            0x09: lambda: s(0x02) + c(2, (0x02, 0x01, 0x1B)),
            0x0A: lambda: c(3, (0x02, 0x01, 0x1A, 0x06, 0x1B)) + string + blob,
            0x0B: lambda: 2 + c(2, (0x04, 0x08, 0x17)) + blob,
            0x0C: lambda: c(5, (0x06, 0x04, 0x01, 0x02, 0x08, 0x09, 0x0A, 0x00, 0x0E, 0x17,
                                0x14, 0x11, 0x1A, 0x1B, 0x20, 0x23, 0x26, 0x27, 0x28, 0x2A, 0x2C, 0x2B))
                + c(3, (0x06, 0x0A)) + blob,
            0x0D: lambda: c(1, (0x04, 0x08)) + blob,
            0x0E: lambda: 2 + c(2, (0x02, 0x06, 0x20)) + blob,
            0x0F: lambda: 2 + 4 + s(0x02),
            0x10: lambda: 4 + s(0x04),
            0x11: lambda: blob,
            0x12: lambda: s(0x02) + s(0x14),
            0x13: lambda: s(0x14),
            0x14: lambda: 2 + string + c(2, (0x02, 0x01, 0x1B)),
            0x15: lambda: s(0x02) + s(0x17),
            0x16: lambda: s(0x17),
            0x17: lambda: 2 + string + blob,
            0x18: lambda: 2 + s(0x06) + c(1, (0x14, 0x17)),
            0x19: lambda: s(0x02) + c(1, (0x06, 0x0A)) + c(1, (0x06, 0x0A)),
            0x1A: lambda: string,
            0x1B: lambda: blob,
            0x1C: lambda: 2 + c(1, (0x04, 0x06)) + string + s(0x1A),
            0x1D: lambda: 4 + s(0x04),
            0x1E: lambda: 8,
            0x1F: lambda: 4,
            0x20: lambda: 16 + blob + string + string,
        }[table]()

    def row_offset(self, table: int, row: int, what: str) -> int:
        if table not in self.offsets:
            raise MetadataError(f"{what} 缺少表 0x{table:02x}")
        if not 1 <= row <= self.rows[table]:
            raise MetadataError(f"{what} 行号越界：{table:#x}/{row}")
        return self.offsets[table] + (row - 1) * self.row_size(table)

    def index(self, offset: int) -> int:
        if offset + 2 > self.end:
            raise MetadataError("索引越界")
        return _u16(self.data, offset)

    def coded(self, offset: int, bits: int, tables: tuple[int, ...]) -> tuple[int, int]:
        size = self._coded(bits, tables)
        if size == 2:
            value = self.index(offset)
        else:
            _need(self.data, offset, 4, "coded index")
            value = _u32(self.data, offset)
        mask = (1 << bits) - 1
        return value & mask, value >> bits

    def _heap_index(self, offset: int, flag: int) -> int:
        return _u32(self.data, offset) if self.heap_sizes & flag else self.index(offset)

    def string_index(self, offset: int) -> int:
        return self._heap_index(offset, self.HEAP_STRING)

    def blob_index(self, offset: int) -> int:
        return self._heap_index(offset, self.HEAP_BLOB)


def _parse_pe(data: bytes) -> dict:
    if len(data) < 0x40 or data[:2] != b"MZ":
        raise MetadataError("不是 PE 文件（缺少 MZ）")
    pe = _u32(data, 0x3C, "e_lfanew")
    _need(data, pe, 24, "PE 头")
    if data[pe:pe + 4] != b"PE\0\0":
        raise MetadataError("PE 签名不正确")
    machine, sections_count = struct.unpack_from("<HH", data, pe + 4)
    optional_size = _u16(data, pe + 20, "SizeOfOptionalHeader")
    optional = pe + 24
    _need(data, optional, optional_size, "OptionalHeader")
    magic = _u16(data, optional, "OptionalHeader.Magic")
    if magic == 0x10B:
        directories = optional + 96
        number_slot = optional + 92
    elif magic == 0x20B:
        directories = optional + 112
        number_slot = optional + 108
    else:
        raise MetadataError(f"未知可选头 Magic：0x{magic:x}")
    count = _u32(data, number_slot, "NumberOfRvaAndSizes")
    if count < 15:
        raise MetadataError("缺少 CLI 数据目录")
    cli_rva = _u32(data, directories + 14 * 8, "CLI RVA")
    cli_size = _u32(data, directories + 14 * 8 + 4, "CLI Size")
    if cli_rva == 0 or cli_size < 72:
        raise MetadataError("CLI 头缺失或过短")
    sections_start = optional + optional_size
    sections = []
    for index in range(sections_count):
        offset = sections_start + index * 40
        _need(data, offset, 40, "节头")
        virtual_size = _u32(data, offset + 8)
        virtual_address = _u32(data, offset + 12)
        raw_size = _u32(data, offset + 16)
        raw_pointer = _u32(data, offset + 20)
        _need(data, raw_pointer, raw_size, "节原始数据") if raw_size else None
        sections.append((virtual_address, virtual_size, raw_pointer, raw_size))
    cli = _rva_to_offset(sections, cli_rva, 72, "CLI 头")
    metadata_rva = _u32(data, cli + 8, "MetaData RVA")
    metadata_size = _u32(data, cli + 12, "MetaData Size")
    if metadata_rva == 0 or metadata_size < 32:
        raise MetadataError("元数据目录缺失")
    metadata = _rva_to_offset(sections, metadata_rva, metadata_size, "元数据根")
    if data[metadata:metadata + 4] != b"BSJB":
        raise MetadataError("元数据签名不是 BSJB")
    version_length = _u32(data, metadata + 12, "VersionLength")
    _need(data, metadata + 16, version_length, "版本字符串")
    cursor = metadata + 16 + ((version_length + 3) & ~3)
    flags, stream_count = struct.unpack_from("<HH", data, cursor)
    cursor += 4
    streams: dict[str, tuple[int, int]] = {}
    for _ in range(stream_count):
        _need(data, cursor, 8, "流头")
        offset = _u32(data, cursor)
        size = _u32(data, cursor + 4)
        cursor += 8
        end = data.find(b"\0", cursor, metadata + metadata_size)
        if end < 0:
            raise MetadataError("流名缺少结束符")
        name = data[cursor:end].decode("ascii", "strict")
        cursor = (end + 1 + 3) & ~3
        if metadata + offset + size > len(data):
            raise MetadataError(f"流 {name} 超出文件")
        streams[name] = (metadata + offset, size)
    tables_key = "#~" if "#~" in streams else "#-" if "#-" in streams else None
    if tables_key is None:
        raise MetadataError("缺少 #~/#- 元数据表流")
    for required in ("#Strings", "#Blob"):
        if required not in streams:
            raise MetadataError(f"缺少 {required} 堆")
    return {"sections": sections, "streams": streams, "tables_key": tables_key}


def _parse_type_ref(tables: _Tables, strings: bytes, row: int) -> tuple[str, str]:
    offset = tables.row_offset(0x01, row, "TypeRef")
    bits_scope = (0x00, 0x1A, 0x23, 0x01)
    offset += tables._coded(2, bits_scope)
    string_size = 4 if tables.heap_sizes & _Tables.HEAP_STRING else 2
    type_name_index = tables.string_index(offset)
    namespace_index = tables.string_index(offset + string_size)
    return _read_string(strings, namespace_index, "TypeRef.Namespace"), _read_string(strings, type_name_index, "TypeRef.Name")


def _parse_member_ref(tables: _Tables, strings: bytes, row: int) -> tuple[str, int, int]:
    offset = tables.row_offset(0x0A, row, "MemberRef")
    parent_tables = (0x02, 0x01, 0x1A, 0x06, 0x1B)
    tag, parent_row = tables.coded(offset, 3, parent_tables)
    offset += tables._coded(3, parent_tables)
    name_index = tables.string_index(offset)
    # Signature blob 索引紧跟名称之后，这里只需要名称与父级。
    return _read_string(strings, name_index, "MemberRef.Name"), tag, parent_row


def _parse_assembly(tables: _Tables, strings: bytes) -> str:
    if tables.rows[0x20] != 1:
        raise MetadataError(f"Assembly 表行数应为 1，实际 {tables.rows[0x20]}")
    offset = tables.row_offset(0x20, 1, "Assembly")
    blob_size = 4 if tables.heap_sizes & _Tables.HEAP_BLOB else 2
    # HashAlgId 4、版本 8、Flags 4、PublicKey blob、Name string、Culture string
    name_offset = offset + 16 + blob_size
    name_index = tables.string_index(name_offset)
    return _read_string(strings, name_index, "Assembly.Name")


def _custom_attribute_value(tables: _Tables, blob: bytes, blob_index: int, what: str) -> tuple[str | None, str | None]:
    if blob_index == 0 or blob_index >= len(blob):
        raise MetadataError(f"{what} Blob 索引越界：{blob_index}")
    length, used = _compressed_uint(blob, blob_index, len(blob), what)
    start = blob_index + used
    if start + length > len(blob):
        raise MetadataError(f"{what} Blob 截断")
    payload = blob[start:start + length]
    if len(payload) < 2 or struct.unpack_from("<H", payload, 0)[0] != 1:
        raise MetadataError(f"{what} 自定义特性缺少 Prolog 0x0001")
    cursor = 2
    key, key_used = _read_serstring(payload, cursor, len(payload), f"{what}.key")
    cursor += key_used
    value, value_used = _read_serstring(payload, cursor, len(payload), f"{what}.value")
    cursor += value_used
    # AssemblyMetadataAttribute(string, string) 只有两个固定参数；后面可以有命名参数，不参与 marker。
    return key, value


def inspect_assembly(path: Path) -> dict:
    try:
        data = Path(path).read_bytes()
    except OSError as error:
        raise MetadataError(f"无法读取程序集：{error}") from error
    pe = _parse_pe(data)
    streams = pe["streams"]
    table_start, table_size = streams[pe["tables_key"]]
    tables = _Tables(data, table_start, table_size)
    strings = data[streams["#Strings"][0]:streams["#Strings"][0] + streams["#Strings"][1]]
    blob_start, blob_size = streams["#Blob"]
    blob = data[blob_start:blob_start + blob_size]
    assembly_name = _parse_assembly(tables, strings)

    markers: list[str] = []
    for row in range(1, tables.rows[0x0C] + 1):
        offset = tables.row_offset(0x0C, row, "CustomAttribute")
        parent_tables = (0x06, 0x04, 0x01, 0x02, 0x08, 0x09, 0x0A, 0x00, 0x0E, 0x17,
                         0x14, 0x11, 0x1A, 0x1B, 0x20, 0x23, 0x26, 0x27, 0x28, 0x2A, 0x2C, 0x2B)
        parent_tag, parent_row = tables.coded(offset, 5, parent_tables)
        offset += tables._coded(5, parent_tables)
        type_tables = (0x06, 0x0A)
        type_size = tables._coded(3, type_tables)
        if type_size == 2:
            type_value = tables.index(offset)
        else:
            type_value = _u32(data, offset)
        offset += type_size
        type_tag, type_row = type_value & 7, type_value >> 3
        value_index = tables.blob_index(offset)
        # Assembly 表是所有配置的目标；其他 parent 的 metadata 不参与判定。
        if parent_tag != 0x0E or type_tag != 3:
            continue
        name, parent_kind, type_ref_row = _parse_member_ref(tables, strings, type_row)
        if name != ".ctor" or parent_kind != 1:
            continue
        namespace, type_name = _parse_type_ref(tables, strings, type_ref_row)
        if namespace != "System.Reflection" or type_name != "AssemblyMetadataAttribute":
            continue
        key, value = _custom_attribute_value(tables, blob, value_index, f"CustomAttribute[{row}]")
        if key == POLICY_KEY:
            if value is None:
                raise MetadataError(f"{POLICY_KEY} 的值为 null")
            markers.append(value)
    if len(markers) > 1:
        raise MetadataError(f"{POLICY_KEY} 出现多次：{markers}")
    return {
        "assemblyName": assembly_name,
        "marker": markers[0] if markers else None,
        "path": str(Path(path)),
        "metadata": f"{pe['tables_key']} tables={tables.rows[0x0C]} customAttributes",
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--dll", type=Path, required=True)
    args = parser.parse_args()
    try:
        result = inspect_assembly(args.dll)
    except (MetadataError, OSError, struct.error, UnicodeDecodeError) as error:
        print(f"策略 marker 读取失败：{error}", file=sys.stderr)
        return 4
    print(json.dumps(result, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
