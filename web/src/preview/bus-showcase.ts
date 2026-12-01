// Babylon.js pack preview: a rotating showcase of the loaded pack's bus
// (parts + textures straight from the .bspk), shown at the menu.
// Deep module imports — the @babylonjs/core barrel pulls the whole engine
// (~7 MB) into the bundle; importing modules directly tree-shakes it.

import { ArcRotateCamera } from '@babylonjs/core/Cameras/arcRotateCamera'
import { Engine } from '@babylonjs/core/Engines/engine'
import { DirectionalLight } from '@babylonjs/core/Lights/directionalLight'
import { HemisphericLight } from '@babylonjs/core/Lights/hemisphericLight'
import { StandardMaterial } from '@babylonjs/core/Materials/standardMaterial'
import { Texture } from '@babylonjs/core/Materials/Textures/texture'
import { Color3 } from '@babylonjs/core/Maths/math.color'
import { Quaternion, Vector3 } from '@babylonjs/core/Maths/math.vector'
import { Mesh } from '@babylonjs/core/Meshes/mesh'
import { VertexData } from '@babylonjs/core/Meshes/mesh.vertexData'
import { TransformNode } from '@babylonjs/core/Meshes/transformNode'
import { Scene } from '@babylonjs/core/scene'
import type { BusDef, Manifest, PackFile, PartDef } from '../types'
import { asBlob } from '../types'
import { parseBmsh } from './bmsh'

const GRAY = new Color3(0.78, 0.8, 0.82)

interface Built {
  root: TransformNode
  title: string
  sub: string
}

export class BusShowcase {
  private engine: Engine | null = null
  private scene: Scene | null = null
  private camera: ArcRotateCamera | null = null
  private built: Built | null = null
  private card: HTMLElement
  private titleEl: HTMLElement
  private visible = false

  constructor() {
    this.card = document.getElementById('preview') as HTMLElement
    this.titleEl = document.getElementById('previewTitle') as HTMLElement
    window.addEventListener('resize', () => this.engine?.resize())
  }

  /** Build (or rebuild) the showcase from a freshly loaded pack. */
  build(files: PackFile[], manifest: Manifest) {
    const busDirEntry = manifest.buses[0]
    if (!busDirEntry) return // no bus in this pack — no preview
    const dir = `buses/${busDirEntry.replace(/^buses\//, '')}`
    const byName = new Map(files.map((f) => [f.name, f]))
    const busJson = byName.get(`${dir}/bus.json`)
    const partsJson = byName.get(`${dir}/parts.json`)
    if (!busJson || !partsJson) return

    let bus: BusDef
    let parts: PartDef[]
    try {
      bus = JSON.parse(new TextDecoder().decode(busJson.data)) as BusDef
      parts = JSON.parse(new TextDecoder().decode(partsJson.data)) as PartDef[]
    } catch {
      return
    }

    if (!this.engine) {
      const canvas = document.getElementById('previewCanvas') as HTMLCanvasElement
      this.engine = new Engine(canvas, true, { preserveDrawingBuffer: true }, false)
      this.scene = this.makeScene(this.engine)
    } else if (this.built) {
      this.built.root.dispose(false, true) // old showcase materials + meshes
    }
    const scene = this.scene
    if (!scene) return

    const root = new TransformNode('busRoot', scene)
    // collider gizmo parts ride along in parts.json as flat slabs scaled to
    // the collider size (e.g. 8 x 16.6 m on a 2.9 x 14.4 m bus) — a part
    // scaled far beyond the bus' own footprint is not bodywork
    const dims = bus.dims
    const bodyParts = parts.filter(
      (p) =>
        Math.abs(p.transform.scale[0]) <= dims.width * 1.35 &&
        Math.abs(p.transform.scale[2]) <= dims.length * 1.35 &&
        Math.abs(p.transform.scale[1]) <= dims.height * 2.5,
    )
    let ok = 0
    for (const part of bodyParts) {
      if (this.addPart(part, byName, root, scene)) ok++
    }
    if (!ok) {
      root.dispose(false, true)
      this.built = null
      return
    }

    this.built = {
      root,
      title: bus.name || manifest.name,
      sub: `${bodyParts.length} parts · ${dims.length.toFixed(1)} m — ${manifest.name}`,
    }
    this.titleEl.textContent = `${this.built.title}  ${this.built.sub}`

    // test/inspection handle (matches the engine's __BUSDEBUG pattern)
    ;(window as unknown as { __PREVIEW: unknown }).__PREVIEW = {
      engine: this.engine,
      scene: this.scene,
      root,
      bus,
      parts: parts.length,
    }

    // frame the bus: target its center, radius from its length
    const d = bus.dims
    this.camera?.setPosition(
      new Vector3(
        d.center[0] + d.length * 0.55,
        d.center[1] + d.height * 0.9,
        d.center[2] + d.length * 0.55,
      ),
    )
    if (this.camera) {
      this.camera.target = new Vector3(d.center[0], d.center[1], d.center[2])
      this.camera.lowerRadiusLimit = d.length * 0.45
      this.camera.upperRadiusLimit = d.length * 1.6
    }
    this.renderIfVisible()
  }

  /** Show at the menu, pause while driving (the game canvas takes over).
   *  Recomputed every call — a pack can arrive while already at the menu. */
  setState(state: number) {
    const want = state === 1 // GameState::Menu
    const changed = want !== this.visible
    this.visible = want
    this.card.classList.toggle('hidden', !want || !this.built)
    if (changed || this.built) this.renderIfVisible()
  }

  private renderIfVisible() {
    if (!this.engine || !this.scene) return
    if (this.visible && this.built) {
      this.engine.runRenderLoop(() => this.scene?.render())
    } else {
      this.engine.stopRenderLoop()
    }
  }

  private makeScene(engine: Engine): Scene {
    const scene = new Scene(engine)
    scene.useRightHandedSystem = true // pack geometry is in engine (RH) space
    scene.clearColor.set(0.05, 0.08, 0.16, 1)

    const camera = new ArcRotateCamera(
      'cam',
      Math.PI / 2.6,
      1.18,
      12,
      new Vector3(0, 1.5, 0),
      scene,
    )
    camera.lowerBetaLimit = 0.15
    camera.upperBetaLimit = Math.PI / 2 + 0.2
    camera.useAutoRotationBehavior = true // the slow turntable
    if (camera.autoRotationBehavior) camera.autoRotationBehavior.idleRotationSpeed = 0.12
    camera.detachControl()
    this.camera = camera

    const hemi = new HemisphericLight('hemi', new Vector3(0.2, 1, 0.1), scene)
    hemi.intensity = 1.0
    hemi.groundColor = new Color3(0.3, 0.32, 0.36) // fill the underside
    const dir = new DirectionalLight('dir', new Vector3(-0.5, -1, 0.35), scene)
    dir.intensity = 1.0
    return scene
  }

  private addPart(
    part: PartDef,
    byName: Map<string, PackFile>,
    root: TransformNode,
    scene: Scene,
  ): boolean {
    const bmshFile = byName.get(part.mesh)
    if (!bmshFile) return false
    const bmsh = parseBmsh(bmshFile.data)
    if (!bmsh) return false

    const mesh = new Mesh(part.mesh.split('/').pop() || 'part', scene)
    const vd = new VertexData()
    vd.positions = bmsh.positions
    if (bmsh.normals) vd.normals = bmsh.normals
    if (bmsh.uvs) vd.uvs = bmsh.uvs
    vd.indices = bmsh.indices
    vd.applyToMesh(mesh, false)

    const mat = new StandardMaterial(`${part.mesh}.mat`, scene)
    mat.specularColor = new Color3(0.05, 0.05, 0.05)
    // the pack's winding is reversed for Bevy's front-face convention — the
    // opposite of Babylon's, so culling would hide the outside of the bus
    mat.backFaceCulling = false
    if (part.texture) {
      const texFile = byName.get(part.texture)
      if (texFile) {
        const url = URL.createObjectURL(
          new Blob([asBlob(texFile.data)], {
            type: part.texture.endsWith('.jpg') ? 'image/jpeg' : 'image/png',
          }),
        )
        const tex = new Texture(url, scene)
        tex.hasAlpha = false
        mat.diffuseTexture = tex
        // the blob URL is only needed until Babylon uploaded the texture
        tex.onLoadObservable.addOnce(() => URL.revokeObjectURL(url))
      }
    }
    if (part.color) {
      mat.diffuseColor = new Color3(part.color[0], part.color[1], part.color[2])
    } else if (!mat.diffuseTexture) {
      mat.diffuseColor = GRAY
    }
    mesh.material = mat

    const { pos, rot, scale } = part.transform
    mesh.position.set(pos[0], pos[1], pos[2])
    mesh.rotationQuaternion = new Quaternion(rot[0], rot[1], rot[2], rot[3])
    mesh.scaling.set(scale[0], scale[1], scale[2])
    mesh.parent = root
    return true
  }
}
