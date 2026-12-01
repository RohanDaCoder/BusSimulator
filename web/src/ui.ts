// DOM shell: boot overlay, pack bar, forms, boot watch.

import { cacheClear } from './cache'
import { fetchPackUrl, handlePackBytes, type PackHooks } from './pack'

export type ElementId =
  | 'boot'
  | 'bootmsg'
  | 'bootstatus'
  | 'packbar'
  | 'packstatus'
  | 'packfile'
  | 'packurl'
  | 'urlform'
  | 'clearbtn'
  | 'hidebtn'
  | 'hint'
  | 'preview'
  | 'previewCanvas'
  | 'previewTitle'

export const $ = (id: ElementId): HTMLElement => {
  const el = document.getElementById(id)
  if (!el) throw new Error(`missing #${id}`)
  return el
}

export const say = (t: string) => {
  ;($('bootstatus') as HTMLElement & { textContent: string }).textContent = t
}

export const setStatus = (t: string) => {
  $('packstatus').textContent = t
}

export const setStatusError = (t: string) => {
  $('packstatus').innerHTML = '<span class="err"></span>'
  const el = $('packstatus').querySelector('.err')
  if (el) el.textContent = t
}

export const packHooks: PackHooks = { say, setStatus, setStatusError, onLoaded: () => {} }

export function showBootError(err: unknown) {
  $('boot').innerHTML = `<div class="box">Failed to start: ${String(err)}</div>`
}

export function initUi() {
  // upload button
  $('packfile').addEventListener('change', async (e) => {
    const input = e.currentTarget as HTMLInputElement
    const f = input.files?.[0]
    if (!f) return
    setStatus(`reading ${f.name} …`)
    try {
      await handlePackBytes(await f.arrayBuffer(), f.name, packHooks)
    } catch (err) {
      console.warn(err)
    }
    input.value = ''
  })

  // url form
  $('urlform').addEventListener('submit', async (e) => {
    e.preventDefault()
    const url = ($('packurl') as HTMLInputElement).value.trim()
    if (!url) return
    if (url.startsWith('http:')) {
      setStatus('only https:// URLs can be loaded (browser rule)')
      return
    }
    setStatus(`loading ${url} …`)
    try {
      const bytes = await fetchPackUrl(url, { quiet: true })
      await handlePackBytes(bytes, url.split('/').pop() || url, packHooks)
      const newQ = new URLSearchParams(location.search)
      newQ.set('url', url)
      history.replaceState(null, '', `?${newQ.toString()}`)
    } catch (err) {
      setStatusError(`load failed: ${(err as Error).message}`)
    }
  })

  $('clearbtn').addEventListener('click', async () => {
    await cacheClear()
    setStatus('cached pack cleared — reload to load another pack')
  })

  $('hidebtn').addEventListener('click', () => $('packbar').classList.add('hidden'))

  // boot overlay done when the bevy canvas appears; show pack bar too
  const bootWatch = setInterval(() => {
    if (document.querySelector('canvas')) {
      $('boot').classList.add('done')
      $('packbar').classList.remove('hidden')
      clearInterval(bootWatch)
      window.dispatchEvent(new Event('resize'))
      // engine tone starts with the first keypress (autoplay policy)
    }
  }, 100)
}
