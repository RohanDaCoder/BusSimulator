extends TestCase
## The SCS asset converters (all on synthetic fixture data):
##   PMD/PMG -> ArrayMesh (positions mirrored, winding flipped, UV V flipped,
##   materials embedded per surface), MAT -> StandardMaterial3D (tobj -> dds
##   chain), DDS BC1 decoding to exact known pixels, PMC collision proxies to
##   XZ circles, and the user:// cache round-trip.

const ScsContent := preload("res://src/Content/ScsContent.cs")
const FixtureWriter := preload("res://src/Content/Fixtures/ScsFixtureWriter.cs")

const FIXTURE := "user://scs_fixture"


func run() -> void:
	print("=== scs converters (mesh, material, dds, pmc, cache) ===")
	var writer = FixtureWriter.new()
	var content = ScsContent.new()
	_check("conv: fixture opens", content.OpenDir(ProjectSettings.globalize_path(FIXTURE)))

	# ---- PMD/PMG -> ArrayMesh
	var mesh: ArrayMesh = content.GetMesh("/vehicle/truck/fixture_bus/body")
	_check("conv: model converts to an ArrayMesh", mesh != null and mesh.get_surface_count() == 1)
	if mesh != null and mesh.get_surface_count() > 0:
		var arrays: Array = mesh.surface_get_arrays(0)
		var verts: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
		var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
		var uvs: PackedVector2Array = arrays[Mesh.ARRAY_TEX_UV]
		_check("conv: fixture box has 8 vertices", verts.size() == 8)
		_check("conv: fixture box has 12 triangles", indices.size() == 36)
		# handedness mirror: SCS x = 1.25 (right side) -> engine x = -1.25
		var mirrored := false
		for v in verts:
			if absf(v.x + 1.25) < 0.01 and absf(v.z - 6.0) < 0.01:
				mirrored = true
		_check("conv: positions mirrored to engine handedness (x' = -x)", mirrored)
		# winding flip: SCS front face (4,5,6) -> engine (4,6,5)
		var flipped := indices[0] == 4 and indices[1] == 6 and indices[2] == 5
		_check("conv: triangle winding flipped (b/c swap)", flipped)
		# UV V flip: the fixture writes v = z in SCS space, so vertex 0
		# (z = -6) must carry engine v = 1 - (-6) = 7
		_check("conv: UV V flipped (v' = 1 - v)",
				uvs.size() == 8 and absf(uvs[0].y - 7.0) < 0.001)
		# the surface carries its material (embedded per-surface)
		_check("conv: surface material embedded (body.mat chain)",
				mesh.surface_get_material(0) != null
				and mesh.surface_get_material(0).albedo_texture != null)

	# ---- the material chain: .mat -> .tobj -> BC1 .dds -> texture
	var mesh_mat: StandardMaterial3D = mesh.surface_get_material(0) if mesh != null else null
	if mesh_mat != null:
		var tex: ImageTexture = mesh_mat.albedo_texture
		var img := tex.get_image()
		var c000: Color = img.get_pixel(0, 0)
		# fixture livery: columns 0-1 of each block = color A (200, 30, 30)
		_check("conv: BC1 left half decodes to color A",
				absf(c000.r8 - 200) <= 8 and absf(c000.g8 - 30) <= 8 and absf(c000.b8 - 30) <= 8)
		var c220: Color = img.get_pixel(2, 2)
		# columns 2-3 = color B (240, 220, 40)
		_check("conv: BC1 right half decodes to color B",
				absf(c220.r8 - 240) <= 8 and absf(c220.g8 - 220) <= 8 and absf(c220.b8 - 40) <= 8)

	# ---- the raw DDS decoder on known bytes (decoder-level check)
	var dds: PackedByteArray = writer.ReadEntry(
			ProjectSettings.globalize_path(FIXTURE) + "/ASSETS.scs",
			"/vehicle/truck/fixture_bus/textures/livery.dds")
	var decoded = writer.DecodeDds(dds)
	_check("conv: decoder returns an 8x8 image",
			decoded != null and decoded.get_width() == 8 and decoded.get_height() == 8)
	if decoded != null:
		var a: Color = decoded.get_pixel(1, 1)
		var b: Color = decoded.get_pixel(3, 1)
		_check("conv: BC1 endpoints exact",
				absf(a.r8 - 200) <= 8 and absf(b.r8 - 240) <= 8)

	# ---- PMC collision proxies -> XZ circles (the fixture body.pmc is one
	# 2.5 x 3.2 x 12 box locator at the origin)
	var stats: Dictionary = content.GetStats()
	_check("conv: fixture content carries world data", int(stats.get("objects", 0)) >= 5)
	var instances: Array = content.GetStaticInstances()
	var has_colliders := false
	for inst_v in instances:
		var inst: Dictionary = inst_v
		if str(inst.get("name", "")) == "building" and (inst.get("colliders") as Array).size() >= 2:
			has_colliders = true
	_check("conv: PMC box locator becomes a world collider circle", has_colliders)

	# ---- the cache: a re-open resolves the same mesh from user://cache
	var again = ScsContent.new()
	_check("conv: second open (cache path) succeeds",
			again.OpenDir(ProjectSettings.globalize_path(FIXTURE)))
	var mesh2: ArrayMesh = again.GetMesh("/vehicle/truck/fixture_bus/body")
	_check("conv: cached mesh round-trips",
			mesh2 != null and mesh2.get_surface_count() == mesh.get_surface_count())
	var cache_dir := ProjectSettings.globalize_path("user://cache")
	var cache_files := 0
	if DirAccess.dir_exists_absolute(cache_dir):
		for dir in DirAccess.get_directories_at(cache_dir):
			cache_files += DirAccess.get_files_at(cache_dir + "/" + dir).size()
	_check("conv: cache populated under user://cache/<mod-hash>", cache_files > 0)
