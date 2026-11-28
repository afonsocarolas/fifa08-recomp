"""Read and write FIFA 08's game database (data/db/fifa_ng_db.db, Xbox 360,
big-endian), using the field names from fifa_ng_db-meta.xml.

Layout:
  header   "DB\\0\\x08", u32 1, u32 file size, u32 0, u32 table count, u32 crc
  tables   (shortname[4], u32 offset) per table, then u32 crc; offsets count
           from the end of that list
  table    u32 ?, u32 record bytes, u32 record bits, u32 ?, u16 records,
           u16 valid records, u32 ?, u8 field count, 7 bytes, u32 crc, then
           (u32 type, u32 bit offset, shortname[4], u32 bits) per field, then
           the records
  field    type 0 = string (bytes, NUL padded), 3 = integer (stored minus
           the field's rangelow), 4 = float
"""
import re
import struct
import sys


class Field:
    def __init__(self, name, short, ftype, bit_offset, bits, low):
        self.name, self.short, self.type = name, short, ftype
        self.bit_offset, self.bits, self.low = bit_offset, bits, low


class Table:
    def __init__(self, db, name, short, offset):
        self.db, self.name, self.short, self.offset = db, name, short, offset
        d = db.data
        (_, self.record_size, _, _, self.count, self.valid, _,
         nfields) = struct.unpack_from(">IIIIHHIB", d, offset)
        meta = db.meta_fields.get(name, {})
        self.fields = {}
        for i in range(nfields):
            ftype, bit_offset, short_f, bits = struct.unpack_from(">II4sI", d, offset + 0x24 + i * 16)
            short_f = short_f.decode("latin-1")
            fname, low = meta.get(short_f, (short_f, 0))
            self.fields[fname] = Field(fname, short_f, ftype, bit_offset, bits, low)
        self.records_offset = offset + 0x24 + nfields * 16

    def _record(self, index):
        return self.records_offset + index * self.record_size

    def get(self, index, name):
        f = self.fields[name]
        base = self._record(index)
        d = self.db.data
        if f.type == 0:
            raw = d[base + f.bit_offset // 8:base + (f.bit_offset + f.bits) // 8]
            return raw.split(b"\0", 1)[0].decode("latin-1")
        if f.type == 4:
            return struct.unpack_from(">f", d, base + f.bit_offset // 8)[0]
        return self._get_bits(base, f.bit_offset, f.bits) + f.low

    def set(self, index, name, value):
        f = self.fields[name]
        base = self._record(index)
        if f.type == 0:
            raw = value.encode("latin-1")[: f.bits // 8 - 1]
            start = base + f.bit_offset // 8
            self.db.data[start:start + f.bits // 8] = raw.ljust(f.bits // 8, b"\0")
        elif f.type == 4:
            struct.pack_into(">f", self.db.data, base + f.bit_offset // 8, value)
        else:
            v = int(value) - f.low
            if not 0 <= v < (1 << f.bits):
                raise ValueError(f"{name}={value} out of range")
            self._set_bits(base, f.bit_offset, f.bits, v)

    # Integers are a big-endian bit stream: most significant bit first,
    # starting at the top bit of each byte.
    def _get_bits(self, base, bit_offset, bits):
        d = self.db.data
        v = 0
        for b in range(bit_offset, bit_offset + bits):
            v = v << 1 | (d[base + b // 8] >> (7 - b % 8) & 1)
        return v

    def _set_bits(self, base, bit_offset, bits, v):
        d = self.db.data
        for i, b in enumerate(range(bit_offset, bit_offset + bits)):
            mask = 0x80 >> (b % 8)
            if v >> (bits - 1 - i) & 1:
                d[base + b // 8] |= mask
            else:
                d[base + b // 8] &= ~mask & 0xFF

    def rows(self):
        for i in range(self.valid):
            yield {name: self.get(i, name) for name in self.fields}


class Database:
    def __init__(self, data, meta_xml):
        self.data = bytearray(data)
        if self.data[:4] != b"DB\0\x08":
            raise ValueError("not a FIFA database")
        self.meta_fields, short_to_name = {}, {}
        for t in re.finditer(r'<table name="([^"]+)" shortname="([^"]+)".*?</table>', meta_xml, re.S):
            short_to_name[t.group(2)] = t.group(1)
            fields = self.meta_fields[t.group(1)] = {}
            for f in re.finditer(r"<field ([^>]*)/>", t.group(0)):
                attrs = dict(re.findall(r'(\w+)="([^"]*)"', f.group(1)))
                fields[attrs["shortname"]] = (attrs["name"], int(attrs.get("rangelow") or 0))
        count = struct.unpack_from(">I", self.data, 0x10)[0]
        base = 0x18 + count * 8 + 4
        self.tables = {}
        for i in range(count):
            short, offset = struct.unpack_from(">4sI", self.data, 0x18 + i * 8)
            short = short.decode("latin-1")
            name = short_to_name.get(short, short)
            self.tables[name] = Table(self, name, short, base + offset)


if __name__ == "__main__":
    db = Database(open(sys.argv[1], "rb").read(), open(sys.argv[2], encoding="latin-1").read())
    table = db.tables[sys.argv[3]]
    for row in table.rows():
        print(row)
