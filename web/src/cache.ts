// IndexedDB pack cache (raw .bspk bytes — survive reloads).
import { dbg } from './debug'

interface CachedPack {
  name: string
  bytes: ArrayBuffer
}

const DB = 'bussid-packs'

function idb(): Promise<IDBDatabase> {
  return new Promise((res, rej) => {
    const r = indexedDB.open(DB, 1)
    r.onupgradeneeded = () => r.result.createObjectStore('packs')
    r.onsuccess = () => res(r.result)
    r.onerror = () => rej(r.error)
  })
}

export async function cacheGet(): Promise<CachedPack | null> {
  try {
    const db = await idb()
    return await new Promise((res, rej) => {
      const t = db.transaction('packs').objectStore('packs').get('bspk')
      t.onsuccess = () => res((t.result as CachedPack | undefined) ?? null)
      t.onerror = () => rej(t.error)
    })
  } catch {
    return null
  }
}

export async function cachePut(name: string, bytes: ArrayBuffer | Uint8Array) {
  try {
    const buf = bytes instanceof ArrayBuffer ? bytes : (bytes.buffer as ArrayBuffer) // normalize
    const db = await idb()
    await new Promise((res, rej) => {
      const t = db
        .transaction('packs', 'readwrite')
        .objectStore('packs')
        .put({ name, bytes: buf } satisfies CachedPack, 'bspk')
      t.onsuccess = res
      t.onerror = () => rej(t.error)
    })
    dbg('idb: cached', buf.byteLength, 'bytes as', name)
  } catch {
    dbg('idb: cachePut failed (private mode?)')
  }
}

export async function cacheClear() {
  try {
    const db = await idb()
    await new Promise((res, rej) => {
      const t = db.transaction('packs', 'readwrite').objectStore('packs').delete('bspk')
      t.onsuccess = res
      t.onerror = () => rej(t.error)
    })
  } catch {
    /* nothing cached, nothing to clear */
  }
}
