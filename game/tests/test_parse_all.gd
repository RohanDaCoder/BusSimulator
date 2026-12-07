extends TestCase
## Parse-every-script: every .gd in the project must load and be
## instantiable — catches the def-instead-of-func class of bugs and
## unknown statics at parse time (the CI gate's first line of defense).

func run() -> void:
	print("=== parse: every script in the project ===")
	var scripts := _all_scripts()
	_check("found project scripts (%d)" % scripts.size(), scripts.size() >= 16)
	for path in scripts:
		var s: Script = load(path)
		var ok := s != null and s.can_instantiate()
		_check("parse: %s" % path, ok)


func _all_scripts() -> Array:
	var out: Array = []
	var stack: Array = ["res://"]
	while not stack.is_empty():
		var dir_path: String = stack.pop_back()
		var dir := DirAccess.open(dir_path)
		if dir == null:
			continue
		dir.list_dir_begin()
		var f := dir.get_next()
		while f != "":
			var full := dir_path.path_join(f)
			if dir.current_is_dir():
				if not f.begins_with("."):
					stack.append(full)
			elif f.ends_with(".gd"):
				out.append(full)
			f = dir.get_next()
		dir.list_dir_end()
	return out
