extends RefCounted
## Minimal STORED-only ZIP writer — the synthetic .bspk archives the test
## suite builds are written with it. No compression, no dependencies;
## hand-rolled so the tests stay self-contained (the reference packer in
## tools/ is for real content, not for CI). Pure statics, no state.


## Writes `entries` (name -> PackedByteArray) as a STORED zip at `path`
## (already globalized by the caller). Returns true on success.
static func write(path: String, entries: Dictionary) -> bool:
	var out := PackedByteArray()
	var central := PackedByteArray()
	var names: Array = entries.keys()
	var offsets := {}
	for name: String in names:
		var data: PackedByteArray = entries[name]
		var nb := name.to_utf8_buffer()
		var crc := _crc32(data)
		offsets[name] = out.size()
		out += _u32(0x04034B50)      # local file header
		out += _u16(20)               # version needed
		out += _u16(0)                # flags
		out += _u16(0)                # method: stored
		out += _u16(0)                # mod time
		out += _u16(0)                # mod date
		out += _u32(crc)
		out += _u32(data.size())      # compressed size
		out += _u32(data.size())      # uncompressed size
		out += _u16(nb.size())
		out += _u16(0)                # extra length
		out += nb
		out += data
	for name: String in names:
		var data: PackedByteArray = entries[name]
		var nb := name.to_utf8_buffer()
		var crc := _crc32(data)
		central += _u32(0x02014B50)  # central directory entry
		central += _u16(20)          # version made by
		central += _u16(20)          # version needed
		central += _u16(0)           # flags
		central += _u16(0)           # method
		central += _u16(0)           # mod time
		central += _u16(0)           # mod date
		central += _u32(crc)
		central += _u32(data.size())
		central += _u32(data.size())
		central += _u16(nb.size())
		central += _u16(0)           # extra
		central += _u16(0)           # comment
		central += _u16(0)           # disk start
		central += _u16(0)           # internal attrs
		central += _u32(0)           # external attrs
		central += _u32(offsets[name])
		central += nb
	var cd_offset := out.size()
	out += central
	out += _u32(0x06054B50)          # end of central directory
	out += _u16(0)                   # disk
	out += _u16(0)                   # cd start disk
	out += _u16(names.size())
	out += _u16(names.size())
	out += _u32(central.size())
	out += _u32(cd_offset)
	out += _u16(0)                    # comment length

	var f := FileAccess.open(path, FileAccess.WRITE)
	if f == null:
		return false
	f.store_buffer(out)
	f.close()
	return true


static func _crc32(data: PackedByteArray) -> int:
	var crc := 0xFFFFFFFF
	for b in data:
		crc ^= b
		for i in 8:
			crc = (crc >> 1) ^ (0xEDB88320 if (crc & 1) != 0 else 0)
	return crc ^ 0xFFFFFFFF


static func _u16(v: int) -> PackedByteArray:
	var a := PackedByteArray()
	a.resize(2)
	a.encode_u16(0, v)
	return a


static func _u32(v: int) -> PackedByteArray:
	var a := PackedByteArray()
	a.resize(4)
	a.encode_u32(0, v)
	return a
