// Boot + wiring: engine start, pack boot flow (?url= / cached / hosted
// sample / ?bare), debug handles, audio, Babylon pack preview.
import './style.css'
import { installAudio } from './audio'
import { cacheGet } from './cache'
import { dbg, debugMode, logBootDiagnostics } from './debug'
import {
  bootEngine,
  busName,
  bussid_debug_dump,
  bussid_debug_overlay,
  bussid_debug_set,
  kmh,
  state,
} from './engine'
import { fetchPackUrl, handlePackBytes } from './pack'
import { BusShowcase } from './preview/bus-showcase'
import type { PackFile } from './types'
import { $, initUi, packHooks, showBootError } from './ui'
import { unzip } from './unzip'

logBootDiagnostics()

// push the debug flag into wasm once its exports are callable (idempotent)
if (debugMode) {
  const t0 = performance.now()
  const retry = () => {
    try {
      bussid_debug_set(true)
      dbg('wasm debug set, retries took', `${(performance.now() - t0).toFixed(0)}ms`)
    } catch {
      setTimeout(retry, 150)
    }
  }
  retry()
}

// runtime handle: window.__BUSDEBUG.on() / .off() / .dump() …
declare global {
  interface Window {
    __BUSDEBUG?: {
      on: () => void
      off: () => void
      overlay: (v?: boolean) => void
      dump: () => string
      kmh: () => number
      state: () => number
      bus: () => string
    }
    __unzip?: (buf: ArrayBuffer) => Promise<PackFile[]>
    __kmh?: () => number
  }
}

window.__BUSDEBUG = {
  on: () => {
    bussid_debug_set(true)
    bussid_debug_overlay(true)
    console.log('[debug] verbose logging + overlay ON')
  },
  off: () => {
    bussid_debug_set(false)
    bussid_debug_overlay(false)
    console.log('[debug] debug OFF')
  },
  overlay: (v) => bussid_debug_overlay(v !== false),
  dump: () => {
    const d = bussid_debug_dump()
    console.log(d)
    return d
  },
  kmh: () => kmh(),
  state: () => state(),
  bus: () => busName(),
}
window.__kmh = kmh
window.__unzip = unzip

initUi()
installAudio()

// Babylon pack preview — builds when a pack loads, shows at the menu only
const showcase = new BusShowcase()
packHooks.onLoaded = (files, manifest) => showcase.build(files, manifest)
setInterval(() => showcase.setState(state()), 500)

bootEngine().catch((err) => {
  // wasm-bindgen throws a benign "Using exceptions for control flow" error
  // when main() never returns (the winit event loop is rAF-driven). The game
  // is already running at that point; only surface real startup errors.
  if (!/control flow/.test(String(err))) showBootError(err)
})

// boot flow: ?url= pack, else cached pack — engine starts with defaults and
// the pack is applied the moment it arrives (reload rebuilds the world).
const params = new URLSearchParams(location.search)
const packUrl = params.get('url')
const noCache = params.has('nocache')

;(async () => {
  try {
    if (packUrl) {
      try {
        const bytes = await fetchPackUrl(packUrl, { quiet: false }, (t) => {
          $('bootstatus').textContent = t
        })
        await handlePackBytes(bytes, packUrl.split('/').pop() || packUrl, packHooks)
      } catch (e) {
        $('bootstatus').textContent = `pack could not load: ${(e as Error).message}`
        $('packstatus').innerHTML = '<span class="err"></span>'
        $('packstatus')
          .querySelector('.err')
          ?.replaceChildren(document.createTextNode(`pack failed: ${(e as Error).message}`))
      }
    } else {
      // ?nocache skips the cached pack (stale-pack reload) but the hosted
      // sample still auto-loads for a fresh start
      const cached = noCache ? null : await cacheGet()
      if (cached) {
        dbg('idb cache hit:', cached.name, cached.bytes.byteLength, 'bytes')
        $('bootstatus').textContent = 'loading cached pack …'
        await handlePackBytes(cached.bytes, cached.name, packHooks)
      } else if (!params.has('bare')) {
        // fresh visit: auto-load the hosted sample pack so the game works
        // out of the box (?bare=1 boots the pure engine with no content)
        dbg('idb cache empty — auto-loading sample.bspk')
        try {
          const bytes = await fetchPackUrl('sample.bspk', { quiet: true })
          await handlePackBytes(bytes, 'sample.bspk', packHooks)
        } catch (e) {
          dbg(`sample pack unavailable (engine idles at the menu): ${(e as Error).message}`)
        }
      } else {
        dbg('bare boot — no pack, no auto-load')
      }
    }
  } catch (e) {
    console.warn(e)
  }
})()
