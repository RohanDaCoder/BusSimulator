#!/usr/bin/env python3
"""Generate Unity content for the BusSimulator Windows port repo.

Writes (idempotently, under port/BusSimulator):
  - Assets/_BusSim/Resources/Materials/*.mat   (23 Standard-shader materials)
  - Assets/_BusSim/Scenes/Main.unity             (camera + light + GameRoot/Bootstrap)
  - ProjectSettings/EditorBuildSettings.asset    (references the scene by GUID)
  - .meta files for every file/folder under Assets/ (deterministic UUID-5 GUIDs)

Then validates: YAML parse of all .asset/.unity/.mat/.meta/.yml files, GUID
uniqueness, scene->script and EditorBuildSettings->scene references, asmdef
JSON + reference names, C# brace balance, and Loc.Get() keys against the
localization table. Exits non-zero on any problem.
"""
import json
import math
import re
import sys
import uuid
from pathlib import Path

# resolve the repo root relative to this script (tools/)
REPO = Path(__file__).resolve().parent.parent
ASSETS = REPO / "Assets"

SCENE_REL = "Assets/_BusSim/Scenes/Main.unity"
BOOTSTRAP_REL = "Assets/_BusSim/Scripts/Core/Bootstrap.cs"
GUID_SCENE = "aaaabbbbccccddddeeeeffff00000001"
GUID_BOOTSTRAP = "aaaabbbbccccddddeeeeffff00000002"

# ---------------------------------------------------------------------------
# materials
# ---------------------------------------------------------------------------
# name -> (color rgb, metallic, glossiness, emission rgb or None)
MATERIALS = {
    "BusBody":      ((0.96, 0.96, 0.93), 0.05, 0.32, None),
    "BusAccent":    ((0.80, 0.10, 0.09), 0.05, 0.42, None),
    "Steel":        ((0.74, 0.76, 0.80), 0.85, 0.45, None),
    "GlassDark":    ((0.07, 0.09, 0.12), 0.90, 0.95, None),
    "WheelRubber":  ((0.055, 0.055, 0.06), 0.00, 0.12, None),
    "Sign":         ((0.09, 0.11, 0.15), 0.10, 0.50, (0.02, 0.09, 0.16)),
    "BusLightFront": ((0.85, 0.85, 0.80), 0.00, 0.30, (0.0, 0.0, 0.0)),
    "BusLightRear": ((0.45, 0.05, 0.05), 0.00, 0.30, (0.10, 0.02, 0.02)),
    "Blinker":      ((0.95, 0.55, 0.10), 0.00, 0.30, (0.25, 0.12, 0.02)),
    "InteriorLight": ((0.90, 0.90, 0.82), 0.00, 0.25, (0.35, 0.35, 0.30)),
    "Road":         ((0.23, 0.24, 0.26), 0.00, 0.85, None),
    "RoadLine":     ((0.85, 0.86, 0.88), 0.00, 0.70, None),
    "Concrete":     ((0.62, 0.61, 0.58), 0.00, 0.40, None),
    "Grass":        ((0.30, 0.48, 0.22), 0.00, 0.55, None),
    "Foliage":      ((0.22, 0.42, 0.17), 0.00, 0.60, None),
    "Trunk":        ((0.34, 0.23, 0.15), 0.00, 0.55, None),
    "Shelter":      ((0.14, 0.33, 0.55), 0.10, 0.60, None),
    "Building":     ((0.72, 0.66, 0.55), 0.00, 0.35, None),
    "BuildingAlt":  ((0.55, 0.60, 0.63), 0.00, 0.35, None),
    "Depot":        ((0.50, 0.42, 0.36), 0.00, 0.40, None),
    "FuelSign":     ((0.10, 0.32, 0.12), 0.00, 0.40, (0.02, 0.30, 0.06)),
    "BeaconGreen":  ((0.14, 0.85, 0.25), 0.00, 0.60, (0.05, 0.75, 0.14)),
    "Passenger":    ((0.33, 0.46, 0.72), 0.00, 0.50, None),
}

TEXENVS = ["_BumpMap", "_DetailAlbedoMap", "_DetailMask", "_DetailNormalMap",
           "_EmissionMap", "_MainTex", "_MetallicGlossMap", "_OcclusionMap",
           "_ParallaxMap", "_SpecGlossMap"]


def write_material(name, spec):
    (r, g, b), metallic, gloss, emission = spec
    kw = ["_EMISSION"] if emission else []
    lines = [
        "%YAML 1.1",
        "%TAG !u! tag:unity3d.com,2011:",
        "--- !u!21 &2100000",
        "Material:",
        "  serializedVersion: 8",
        "  m_ObjectHideFlags: 0",
        "  m_CorrespondingSourceObject: {fileID: 0}",
        "  m_PrefabInstance: {fileID: 0}",
        "  m_PrefabAsset: {fileID: 0}",
        f"  m_Name: {name}",
        "  m_Shader: {fileID: 46, guid: 0000000000000000f000000000000000, type: 0}",
        f"  m_ShaderKeywords: {json.dumps(kw) if kw else '[]'}",
        "  m_LightmapFlags: 4",
        "  m_EnableInstancingVariants: 0",
        "  m_DoubleSidedGI: 0",
        "  m_CustomRenderQueue: -1",
        "  stringTagMap: {}",
        "  disabledShaderPasses: []",
        "  m_SavedProperties:",
        "    serializedVersion: 3",
        "    m_TexEnvs:",
    ]
    for env in TEXENVS:
        lines.append(f"    - {env}: {{m_Texture: {{fileID: 0}}, m_Scale: {{x: 1, y: 1}}, "
                     f"m_Offset: {{x: 0, y: 0}}}}")
    lines += [
        "    m_Ints: []",
        "    m_Floats:",
        "    - _BumpScale: 1",
        "    - _Cutoff: 0.5",
        "    - _DetailNormalMapScale: 1",
        "    - _DstBlend: 0",
        "    - _GlossMapScale: 1",
        f"    - _Glossiness: {gloss}",
        "    - _GlossyReflections: 1",
        f"    - _Metallic: {metallic}",
        "    - _Mode: 0",
        "    - _OcclusionStrength: 1",
        "    - _Parallax: 0.02",
        "    - _SmoothnessTextureChannel: 0",
        "    - _SpecularHighlights: 1",
        "    - _SrcBlend: 1",
        "    - _UVSec: 0",
        "    - _ZWrite: 1",
        "    m_Colors:",
        f"    - _Color: {{r: {r}, g: {g}, b: {b}, a: 1}}",
        f"    - _EmissionColor: {{r: {emission[0] if emission else 0}, "
        f"g: {emission[1] if emission else 0}, b: {emission[2] if emission else 0}, a: 1}}",
        "",
    ]
    path = ASSETS / "_BusSim/Resources/Materials" / f"{name}.mat"
    path.write_text("\n".join(lines), encoding="utf-8")
    return path


# ---------------------------------------------------------------------------
# scene
# ---------------------------------------------------------------------------
def quat_euler(x_deg, y_deg, z_deg):
    """Unity Quaternion.Euler: q = Ry(yaw) * Rx(pitch) * Rz(roll)."""
    x, y, z = map(math.radians, (x_deg, y_deg, z_deg))
    sx, cx, sy, cy, sz, cz = math.sin(x / 2), math.cos(x / 2), math.sin(y / 2), \
        math.cos(y / 2), math.sin(z / 2), math.cos(z / 2)
    # a = Rx * Rz
    ax, ay, az, aw = sx * cz, -sx * sz, cx * sz, cx * cz
    # q = Ry * a
    return (cy * ax + sy * az,      # x
            sy * aw + cy * ay,      # y
            cy * az - sy * ax,      # z
            cy * aw)                # w


def fmt_quat(q):
    return "{x: %.6f, y: %.6f, z: %.6f, w: %.6f}" % q


def write_scene():
    light_rot = fmt_quat(quat_euler(50.0, -30.0, 0.0))
    cam_rot = fmt_quat(quat_euler(15.0, 0.0, 0.0))
    scene = f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!29 &1
OcclusionCullingSettings:
  m_ObjectHideFlags: 0
  serializedVersion: 2
  m_OcclusionBakeSettings:
    smallestOccluder: 5
    smallestHole: 0.25
    backfaceThreshold: 100
  m_SceneGUID: 00000000000000000000000000000000
  m_OcclusionCullingData: {{fileID: 0}}
--- !u!104 &2
RenderSettings:
  m_ObjectHideFlags: 0
  serializedVersion: 9
  m_Fog: 0
  m_FogColor: {{r: 0.5, g: 0.5, b: 0.5, a: 1}}
  m_FogMode: 3
  m_FogDensity: 0.01
  m_LinearFogStart: 0
  m_LinearFogEnd: 300
  m_AmbientSkyColor: {{r: 0.2, g: 0.2, b: 0.2, a: 1}}
  m_AmbientEquatorColor: {{r: 0.2, g: 0.2, b: 0.2, a: 1}}
  m_AmbientGroundColor: {{r: 0.2, g: 0.2, b: 0.2, a: 1}}
  m_AmbientIntensity: 1
  m_AmbientMode: 3
  m_SubtractiveShadowColor: {{r: 0.42, g: 0.48, b: 0.63, a: 1}}
  m_SkyboxMaterial: {{fileID: 0}}
  m_HaloStrength: 0.5
  m_FlareStrength: 1
  m_FlareFadeSpeed: 4
  m_HaloTexture: {{fileID: 0}}
  m_SpotCookie: {{fileID: 0}}
  m_DefaultReflectionMode: 0
  m_DefaultReflectionResolution: 128
  m_ReflectionBounces: 1
  m_ReflectionIntensity: 1
  m_CustomReflection: {{fileID: 0}}
  m_Sun: {{fileID: 0}}
  m_IndirectSpecularColor: {{r: 0, g: 0, b: 0, a: 1}}
--- !u!157 &3
LightmapSettings:
  m_ObjectHideFlags: 0
  serializedVersion: 12
  m_GIWorkflowMode: 1
  m_GISettings:
    serializedVersion: 2
    m_BounceScale: 1
    m_IndirectOutputScale: 1
    m_AlbedoBoost: 1
    m_TemporalCoherenceThreshold: 1
    m_EnvironmentLightingMode: 0
    m_EnableBakedLightmaps: 1
    m_EnableRealtimeLightmaps: 0
  m_LightmapEditorSettings:
    serializedVersion: 5
    m_Resolution: 2
    m_BakeResolution: 40
    m_AtlasSize: 1024
    m_AO: 0
    m_AOMaxDistance: 1
    m_CompAOExponent: 1
    m_CompAOExponentDirect: 0
    m_Padding: 2
    m_LightmapParameters: {{fileID: 0}}
    m_TextureCompression: 1
  m_LightingDataAsset: {{fileID: 0}}
--- !u!196 &4
NavMeshSettings:
  serializedVersion: 2
  m_ObjectHideFlags: 0
  m_BuildSettings:
    serializedVersion: 3
    agentTypeID: 0
    agentRadius: 0.5
    agentHeight: 2
    agentSlope: 45
    agentClimb: 0.4
    ledgeDropHeight: 0
    maxJumpAcrossDistance: 0
    minRegionArea: 2
    manualCellSize: 0
    cellSize: 0.16666667
    manualTileSize: 0
    tileSize: 256
    buildHeightMesh: 0
    maxJobWorkers: 0
    preserveTilesOutsideBounds: 0
    debug:
      m_Flags: 0
  m_NavMeshData: {{fileID: 0}}
--- !u!1 &100001
GameObject:
  m_ObjectHideFlags: 0
  serializedVersion: 6
  m_Component:
  - component: {{fileID: 400001}}
  - component: {{fileID: 200001}}
  - component: {{fileID: 810001}}
  m_Layer: 0
  m_Name: Main Camera
  m_TagString: MainCamera
  m_Icon: {{fileID: 0}}
  m_NavMeshLayer: 0
  m_StaticEditorFlags: 0
  m_IsActive: 1
--- !u!4 &400001
Transform:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100001}}
  m_LocalRotation: {cam_rot}
  m_LocalPosition: {{x: 0, y: 24, z: -70}}
  m_LocalScale: {{x: 1, y: 1, z: 1}}
  m_ConstrainProportionsScale: 0
  m_Children: []
  m_Father: {{fileID: 0}}
  m_RootOrder: 0
  m_LocalEulerAnglesHint: {{x: 15, y: 0, z: 0}}
--- !u!20 &200001
Camera:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100001}}
  m_Enabled: 1
  serializedVersion: 2
  m_ClearFlags: 1
  m_BackGroundColor: {{r: 0.55, g: 0.71, b: 0.95, a: 1}}
  m_projectionMatrixMode: 1
  m_GateFitMode: 2
  m_FOVAxisMode: 0
  m_SensorSize: {{x: 36, y: 24}}
  m_LensShift: {{x: 0, y: 0}}
  m_FocalLength: 26.8
  m_NormalizedViewPortRect:
    serializedVersion: 2
    x: 0
    y: 0
    width: 1
    height: 1
  near clip plane: 0.3
  far clip plane: 1200
  field of view: 57
  orthographic: 0
  orthographic size: 5
  m_Depth: -1
  m_CullingMask:
    serializedVersion: 2
    m_Bits: 4294967295
  m_RenderingPath: -1
  m_TargetTexture: {{fileID: 0}}
  m_TargetDisplay: 0
  m_TargetEye: 3
  m_HDR: 1
  m_AllowMSAA: 1
  m_AllowDynamicResolution: 0
  m_ForceIntoRT: 0
  m_OcclusionCulling: 1
  m_StereoConvergence: 10
  m_StereoSeparation: 0.022
--- !u!81 &810001
AudioListener:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100001}}
  m_Enabled: 1
--- !u!1 &100002
GameObject:
  m_ObjectHideFlags: 0
  serializedVersion: 6
  m_Component:
  - component: {{fileID: 400002}}
  - component: {{fileID: 108001}}
  m_Layer: 0
  m_Name: Directional Light
  m_TagString: Untagged
  m_Icon: {{fileID: 0}}
  m_NavMeshLayer: 0
  m_StaticEditorFlags: 0
  m_IsActive: 1
--- !u!4 &400002
Transform:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100002}}
  m_LocalRotation: {light_rot}
  m_LocalPosition: {{x: 0, y: 40, z: 0}}
  m_LocalScale: {{x: 1, y: 1, z: 1}}
  m_ConstrainProportionsScale: 0
  m_Children: []
  m_Father: {{fileID: 0}}
  m_RootOrder: 1
  m_LocalEulerAnglesHint: {{x: 50, y: -30, z: 0}}
--- !u!108 &108001
Light:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100002}}
  m_Enabled: 1
  serializedVersion: 10
  m_Type: 1
  m_Shape: 0
  m_Color: {{r: 1, g: 0.96, b: 0.86, a: 1}}
  m_Intensity: 1.1
  m_Range: 10
  m_SpotAngle: 30
  m_InnerSpotAngle: 21.8
  m_CookieSize: 10
  m_Shadows:
    m_Type: 2
    m_Resolution: -1
    m_CustomResolution: -1
    m_Strength: 1
    m_Bias: 0.05
    m_NormalBias: 0.4
    m_NearPlane: 0.2
    m_CullingMask:
      serializedVersion: 2
      m_Bits: 4294967295
  m_RenderShadows: 1
  m_UseColorTemperature: 0
  m_BoundingSphereOverride: {{x: 0, y: 0, z: 0, w: 0}}
  m_ShadowRadius: 0
  m_ShadowAngle: 0
--- !u!1 &100003
GameObject:
  m_ObjectHideFlags: 0
  serializedVersion: 6
  m_Component:
  - component: {{fileID: 400003}}
  - component: {{fileID: 114001}}
  m_Layer: 0
  m_Name: GameRoot
  m_TagString: Untagged
  m_Icon: {{fileID: 0}}
  m_NavMeshLayer: 0
  m_StaticEditorFlags: 0
  m_IsActive: 1
--- !u!4 &400003
Transform:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100003}}
  m_LocalRotation: {{x: 0, y: 0, z: 0, w: 1}}
  m_LocalPosition: {{x: 0, y: 0, z: 0}}
  m_LocalScale: {{x: 1, y: 1, z: 1}}
  m_ConstrainProportionsScale: 0
  m_Children: []
  m_Father: {{fileID: 0}}
  m_RootOrder: 2
  m_LocalEulerAnglesHint: {{x: 0, y: 0, z: 0}}
--- !u!114 &114001
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100003}}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {{fileID: 11500000, guid: {GUID_BOOTSTRAP}, type: 3}}
  m_Name: 
  m_EditorClassIdentifier: 
"""
    path = REPO / SCENE_REL
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(scene, encoding="utf-8")
    return path


def write_editor_build_settings():
    content = f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!1045 &1
EditorBuildSettings:
  m_ObjectHideFlags: 0
  serializedVersion: 2
  m_Scenes:
  - enabled: 1
    path: {SCENE_REL}
    guid: {GUID_SCENE}
  m_configObjects: {{}}
"""
    path = REPO / "ProjectSettings/EditorBuildSettings.asset"
    path.write_text(content, encoding="utf-8")
    return path


# ---------------------------------------------------------------------------
# meta files
# ---------------------------------------------------------------------------
def guid_for(rel_posix: str) -> str:
    return uuid.uuid5(uuid.NAMESPACE_URL, "bussim-port/" + rel_posix).hex


def meta_for(rel_posix: str, guid: str) -> str:
    ext = Path(rel_posix).suffix
    if ext == ".cs":
        body = ("MonoImporter:\n"
                "  externalObjects: {}\n"
                "  serializedVersion: 2\n"
                "  defaultReferences: []\n"
                "  executionOrder: 0\n"
                "  icon: {instanceID: 0}\n"
                "  userData: \n"
                "  assetBundleName: \n"
                "  assetBundleVariant: \n")
    elif ext == ".asmdef":
        body = ("AssemblyDefinitionImporter:\n"
                "  externalObjects: {}\n"
                "  userData: \n"
                "  assetBundleName: \n"
                "  assetBundleVariant: \n")
    elif ext == ".mat":
        body = ("NativeFormatImporter:\n"
                "  externalObjects: {}\n"
                "  mainObjectFileID: 2100000\n"
                "  userData: \n"
                "  assetBundleName: \n"
                "  assetBundleVariant: \n")
    else:
        body = ("DefaultImporter:\n"
                "  externalObjects: {}\n"
                "  userData: \n"
                "  assetBundleName: \n"
                "  assetBundleVariant: \n")
    header = f"fileFormatVersion: 2\nguid: {guid}\n"
    return header + body


def write_all_metas():
    fixed = {SCENE_REL: GUID_SCENE, BOOTSTRAP_REL: GUID_BOOTSTRAP}
    written = 0
    folder_meta = ("fileFormatVersion: 2\nguid: {g}\nfolderAsset: yes\n"
                   "DefaultImporter:\n  externalObjects: {{}}\n  userData: \n"
                   "  assetBundleName: \n  assetBundleVariant: \n")
    # folders under Assets/
    for d in sorted(ASSETS.rglob("*")):
        if d.is_dir():
            rel = d.relative_to(REPO).as_posix()
            g = fixed.get(rel) or guid_for(rel)
            Path(str(d) + ".meta").write_text(folder_meta.format(g=g), encoding="utf-8")
            written += 1
    # files under Assets/ (never re-wrap .meta files in another .meta)
    for f in sorted(ASSETS.rglob("*")):
        if f.is_file() and not f.name.endswith(".meta"):
            rel = f.relative_to(REPO).as_posix()
            g = fixed.get(rel) or guid_for(rel)
            Path(str(f) + ".meta").write_text(meta_for(rel, g), encoding="utf-8")
            written += 1
    return written


# ---------------------------------------------------------------------------
# validation
# ---------------------------------------------------------------------------
def strip_csharp(src: str) -> str:
    """Remove comments and string/char literals (approximate but safe here)."""
    out = []
    i, n = 0, len(src)
    while i < n:
        c = src[i]
        nxt = src[i + 1] if i + 1 < n else ""
        if c == "/" and nxt == "/":
            while i < n and src[i] != "\n":
                i += 1
        elif c == "/" and nxt == "*":
            i += 2
            while i + 1 < n and not (src[i] == "*" and src[i + 1] == "/"):
                i += 1
            i += 2
        elif c == '"':
            i += 1
            while i < n and src[i] != '"':
                if src[i] == "\\":
                    i += 1
                i += 1
            i += 1
        elif c == "'":
            i += 1
            while i < n and src[i] != "'":
                if src[i] == "\\":
                    i += 1
                i += 1
            i += 1
        else:
            out.append(c)
            i += 1
    return "".join(out)


def validate():
    import yaml  # pip install pyyaml
    errors = []
    guids = {}

    # Unity YAML uses %TAG directives + custom !u! tags; accept them so we can
    # syntax-check the whole stream without caring about semantics.
    class UnityYamlLoader(yaml.SafeLoader):
        pass

    def _unity_ctor(loader, suffix, node):
        if isinstance(node, yaml.ScalarNode):
            return loader.construct_scalar(node)
        if isinstance(node, yaml.SequenceNode):
            return loader.construct_sequence(node)
        if isinstance(node, yaml.MappingNode):
            return loader.construct_mapping(node)
        return None

    UnityYamlLoader.add_multi_constructor("tag:unity3d.com,2011:", _unity_ctor)

    def load_unity(path):
        text = path.read_text(encoding="utf-8")
        # pyyaml resets tag handles after each document while Unity declares the
        # %TAG once for the whole stream; re-inject it per document chunk.
        tag = "%TAG !u! tag:unity3d.com,2011:"
        chunks, cur = [], []
        for ln in text.splitlines():
            if ln.startswith("%"):
                if cur:
                    chunks.append("\n".join(cur))
                    cur = []
                continue
            if ln.startswith("---") and cur:
                chunks.append("\n".join(cur))
                cur = [ln]
            else:
                cur.append(ln)
        if cur:
            chunks.append("\n".join(cur))
        for chunk in chunks:
            if chunk.startswith("---"):
                chunk = tag + "\n" + chunk
            yaml.load(chunk, Loader=UnityYamlLoader)

    # 1. YAML parse everything Unity will parse
    yaml_files = list(REPO.rglob("*.asset")) + list(REPO.rglob("*.unity")) \
        + list(REPO.rglob("*.mat")) + list(REPO.rglob("*.meta")) \
        + list(REPO.rglob("*.yml"))
    for f in sorted(yaml_files):
        try:
            load_unity(f)
        except Exception as e:  # noqa: BLE001
            errors.append(f"YAML parse failed: {f}: {e}")

    # 2. GUID uniqueness + collect
    for m in sorted(ASSETS.rglob("*.meta")):
        text = m.read_text(encoding="utf-8")
        g = re.search(r"^guid: ([0-9a-f]{32})$", text, re.M)
        if not g:
            errors.append(f"meta without guid: {m}")
            continue
        if g.group(1) in guids:
            errors.append(f"duplicate GUID {g.group(1)}: {m} and {guids[g.group(1)]}")
        guids[g.group(1)] = m

    # 3. Scene references Bootstrap script; EBS references scene
    scene_text = (REPO / SCENE_REL).read_text(encoding="utf-8")
    if GUID_BOOTSTRAP not in scene_text:
        errors.append("scene does not reference the Bootstrap script GUID")
    scene_meta = (REPO / (SCENE_REL + ".meta")).read_text(encoding="utf-8")
    if GUID_SCENE not in scene_meta:
        errors.append("scene meta GUID mismatch")
    ebs = (REPO / "ProjectSettings/EditorBuildSettings.asset").read_text(encoding="utf-8")
    if GUID_SCENE not in ebs or SCENE_REL not in ebs:
        errors.append("EditorBuildSettings does not reference the scene")

    # 4. asmdef JSON + references
    asm_names = set()
    for a in ASSETS.rglob("*.asmdef"):
        data = json.loads(a.read_text(encoding="utf-8"))
        asm_names.add(data["name"])
        for ref in data.get("references", []):
            if not ref.startswith("UnityEngine") and ref not in ("nunit.framework.dll",):
                pending_refs = (data["name"], ref)
                globals().setdefault("_pending_refs", set()).add(pending_refs)
    for (owner, ref) in globals().get("_pending_refs", set()):
        if ref not in asm_names:
            errors.append(f"asmdef {owner} references unknown assembly {ref}")

    # 5. C# brace balance + namespace sanity
    for c in sorted(ASSETS.rglob("*.cs")):
        src = strip_csharp(c.read_text(encoding="utf-8"))
        if src.count("{") != src.count("}"):
            errors.append(f"unbalanced braces in {c} "
                         f"({src.count('{')} vs {src.count('}')})")
        if src.count("(") != src.count(")"):
            errors.append(f"unbalanced parens in {c} "
                         f"({src.count('(')} vs {src.count(')')})")
        if "namespace BusSim" not in src and "namespace BusSim" not in \
                c.read_text(encoding="utf-8"):
            errors.append(f"missing BusSim namespace in {c}")

    # 7. Loc keys used in code exist in the table (trailing '.' = dynamic prefix)
    loc_src = (ASSETS / "_BusSim/Scripts/Core/Localization.cs").read_text(encoding="utf-8")
    table_keys = set(re.findall(r'\{ "([a-zA-Z0-9_.]+)", ', loc_src))
    used = set()
    for c in ASSETS.rglob("*.cs"):
        used |= set(re.findall(r'Loc\.Get\("([a-zA-Z0-9_.]+)"', c.read_text(encoding="utf-8")))
    missing = {k for k in used if not k.endswith(".") and k not in table_keys}
    for p in (k for k in used if k.endswith(".")):
        if not any(t.startswith(p) for t in table_keys):
            missing.add(p + " (no table key starts with this prefix)")
    if missing:
        errors.append("Loc keys used but not defined: " + ", ".join(sorted(missing)))
    if not {"ctl.0", "ctl.9", "compass.N", "compass.NW"} <= table_keys:
        errors.append("localization table missing dynamic prefix keys (ctl.N / compass.X)")

    # 7. workflow YAML + manifest JSON parse
    try:
        yaml.safe_load((REPO / ".github/workflows/build.yml").read_text(encoding="utf-8"))
    except Exception as e:  # noqa: BLE001
        errors.append(f"workflow YAML: {e}")
    try:
        json.loads((REPO / "Packages/manifest.json").read_text(encoding="utf-8"))
    except Exception as e:  # noqa: BLE001
        errors.append(f"manifest.json: {e}")

    return errors, len(yaml_files), len(guids), table_keys


def main():
    for name, spec in MATERIALS.items():
        write_material(name, spec)
    scene = write_scene()
    ebs = write_editor_build_settings()
    metas = write_all_metas()
    print(f"wrote {len(MATERIALS)} materials, {scene.name}, {ebs.name}, {metas} meta files")

    errors, yaml_count, guid_count, key_count = validate()
    print(f"validated {yaml_count} YAML files, {guid_count} GUIDs, {key_count} Loc keys")
    if errors:
        print("\nVALIDATION ERRORS:")
        for e in errors:
            print("  -", e)
        sys.exit(1)
    print("ALL CHECKS PASSED")


if __name__ == "__main__":
    main()
