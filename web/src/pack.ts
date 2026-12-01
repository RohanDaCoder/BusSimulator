// .bspk pack pipeline: fetch → unzip → push into the wasm engine, plus the
// pack audio registry (sounds come only from the pack).

import { cachePut } from './cache'
import { dbg } from './debug'
import { bussid_pack_apply, bussid_pack_file, waitForExports } from './engine'
import type { Manifest, PackFile } from './types'
import { asBlob } from './types'
import { unzip } from './unzip'

/** name -> Blob URL for every audio/ entry of the loaded pack */
export const packAudio = new Map<string, string>()

/** hooks for the rest of the shell (UI text, Babylon preview) */
export interface PackHooks {
  say: (text: string) => void
  setStatus: (text: string) => void
  setStatusError: (text: string) => void
  onLoaded: (files: PackFile[], manifest: Manifest) => void
}

/** find a pack audio entry by substring ("engine" / "horn") */
export function packSound(needle: string): string | null {
  const hit = [...packAudio.keys()].find((k) => k.toLowerCase().includes(needle))
  return hit ? (packAudio.get(hit) ?? null) : null
}

async function pushPack(files: PackFile[]) {
  // waits until the wasm exports actually work (instantiation finished)
  await waitForExports()
  const t0 = performance.now()
  let audioN = 0
  for (const { name, data } of files) {
    if (name.startsWith('audio/')) {
      const type = name.endsWith('.ogg') ? 'audio/ogg' : 'audio/wav'
      packAudio.set(name, URL.createObjectURL(new Blob([asBlob(data)], { type })))
      audioN++
    }
    bussid_pack_file(name, data)
  }
  const n = bussid_pack_apply()
  dbg(
    'pushPack: pushed',
    files.length,
    `files (${audioN} audio) + apply() ->`,
    n,
    'in',
    `${(performance.now() - t0).toFixed(0)}ms`,
  )
}

function looksLikeBspk(files: PackFile[]) {
  return files.some(({ name }) => name === 'manifest.json')
}

function parseManifest(files: PackFile[]): Manifest | null {
  const mf = files.find(({ name }) => name === 'manifest.json')
  if (!mf) return null
  try {
    return JSON.parse(new TextDecoder().decode(mf.data)) as Manifest
  } catch {
    return null
  }
}

export async function handlePackBytes(bytes: ArrayBuffer, label: string, hooks: PackHooks) {
  try {
    const files = await unzip(bytes)
    if (!looksLikeBspk(files)) {
      if (files.some(({ name }) => name.endsWith('.apk'))) {
        throw new Error(
          'this looks like the raw XAPK — convert it first:\npython3 bussid_pack.py pack bussid.xapk',
        )
      }
      throw new Error('no manifest.json inside — not a .bspk pack')
    }
    hooks.say(`unpacking ${label} …`)
    await pushPack(files)
    hooks.setStatus(`pack loaded: ${label} (${files.length} files)`)
    hooks.say('')
    const manifest = parseManifest(files)
    if (manifest) hooks.onLoaded(files, manifest)
    await cachePut(label, bytes)
    dbg('cached pack in IndexedDB as', label)
  } catch (e) {
    hooks.say('')
    hooks.setStatusError(`pack error: ${(e as Error).message}`)
    throw e
  }
}

export async function fetchPackUrl(
  url: string,
  { quiet = false }: { quiet?: boolean },
  onProgress?: (text: string) => void,
): Promise<ArrayBuffer> {
  const say = (t: string) => {
    if (onProgress) onProgress(t)
    else if (!quiet) dbg(t)
  }
  if (!quiet) say('downloading pack …')
  const t0 = performance.now()
  const res = await fetch(url, { redirect: 'follow' })
  dbg(
    'fetch',
    url,
    '->',
    res.status,
    res.type,
    'cors:',
    res.headers.get('access-control-allow-origin'),
  )
  if (!res.ok) throw new Error(`HTTP ${res.status}`)
  const total = Number(res.headers.get('content-length')) || 0
  const body = res.body
  if (body) {
    const reader = body.getReader()
    const chunks: Uint8Array[] = []
    let got = 0
    for (;;) {
      const { done, value } = await reader.read()
      if (done) break
      chunks.push(value)
      got += value.length
      if (total) say(`downloading pack … ${((100 * got) / total).toFixed(0)}%`)
    }
    const buf = new Uint8Array(got)
    let o = 0
    for (const c of chunks) {
      buf.set(c, o)
      o += c.length
    }
    dbg(
      'fetch: done',
      got,
      'bytes in',
      `${(performance.now() - t0).toFixed(0)}ms`,
      `(${(got / 1024 / 1024 / ((performance.now() - t0) / 1000)).toFixed(1)} MB/s)`,
    )
    return buf.buffer as ArrayBuffer
  }
  return await res.arrayBuffer()
}
