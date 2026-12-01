// The .bspk unzip worker: minimal ZIP reader (store + deflate via
// DecompressionStream). Runs off the main thread on purpose — every per-entry
// await on the main thread interleaves with the game's rAF frames (a 250 ms
// frame made each entry cost a frame — minutes for a 3,000-entry map pack).
/// <reference lib="webworker" />
import { asBlob, type PackFile } from './types'

async function inflate(data: Uint8Array<ArrayBufferLike>): Promise<Uint8Array<ArrayBufferLike>> {
  const ds = new DecompressionStream('deflate-raw')
  const stream = new Blob([asBlob(data)]).stream().pipeThrough(ds)
  return new Uint8Array(await new Response(stream).arrayBuffer())
}

const ctx = self as unknown as DedicatedWorkerGlobalScope

ctx.onmessage = async (ev: MessageEvent<ArrayBuffer>) => {
  try {
    const u8 = new Uint8Array(ev.data)
    const td = new TextDecoder()
    // find End Of Central Directory
    let eocd = -1
    for (let i = u8.length - 22; i >= 0 && i > u8.length - 66000; i--) {
      if (u8[i] === 0x50 && u8[i + 1] === 0x4b && u8[i + 2] === 0x05 && u8[i + 3] === 0x06) {
        eocd = i
        break
      }
    }
    if (eocd < 0) throw new Error('not a zip file')
    const dv = new DataView(u8.buffer, u8.byteOffset)
    const count = dv.getUint16(eocd + 10, true)
    // walk the central directory for exact entry offsets
    let cd = dv.getUint32(eocd + 16, true)
    const files: PackFile[] = []
    for (let n = 0; n < count; n++) {
      if (dv.getUint32(cd, true) !== 0x02014b50) break
      const method = dv.getUint16(cd + 10, true)
      const csize = dv.getUint32(cd + 20, true)
      const nlen = dv.getUint16(cd + 28, true)
      const elen = dv.getUint16(cd + 30, true)
      const clen = dv.getUint16(cd + 32, true)
      const lho = dv.getUint32(cd + 42, true)
      const name = td.decode(u8.subarray(cd + 46, cd + 46 + nlen))
      // local header: skip its name/extra lengths
      const lnlen = dv.getUint16(lho + 26, true)
      const lelen = dv.getUint16(lho + 28, true)
      const start = lho + 30 + lnlen + lelen
      let data: Uint8Array<ArrayBufferLike> = u8.subarray(start, start + csize)
      if (method === 8) data = await inflate(data)
      else if (method !== 0) throw new Error(`unsupported compression for ${name}`)
      if (!name.endsWith('/')) files.push({ name, data })
      cd += 46 + nlen + elen + clen
    }
    ctx.postMessage({ files })
  } catch (e) {
    ctx.postMessage({ error: String((e as Error)?.message || e) })
  }
}
