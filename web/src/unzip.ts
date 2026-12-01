// Client side of the unzip worker: spawn, hand over the pack bytes, get the
// unzipped file list back (structured clone — the caller still caches the
// raw bytes afterwards, so no transfer).

import { dbg } from './debug'
import type { PackFile } from './types'

export function unzip(buf: ArrayBuffer): Promise<PackFile[]> {
  const t0 = performance.now()
  return new Promise((resolve, reject) => {
    const w = new Worker(new URL('./unzip.worker.ts', import.meta.url), { type: 'module' })
    const done = (fn: () => void) => {
      w.terminate()
      fn()
    }
    w.onmessage = (ev: MessageEvent<{ files?: PackFile[]; error?: string }>) => {
      done(() => {
        if (ev.data.error) reject(new Error(ev.data.error))
        else {
          dbg(
            'unzip (worker):',
            ev.data.files?.length,
            'files in',
            `${(performance.now() - t0).toFixed(0)}ms`,
          )
          resolve(ev.data.files ?? [])
        }
      })
    }
    w.onerror = (ev) => {
      const msg = (ev as ErrorEvent).message || 'failed'
      done(() => reject(new Error(`unzip worker: ${msg}`)))
    }
    w.postMessage(buf)
  })
}
