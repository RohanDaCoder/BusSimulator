// Audio layer — sounds come ONLY from the pack (the engine ships none).
import { kmh } from './engine'
import { packSound } from './pack'

let engineAudio: HTMLAudioElement | null = null
let muted = false

function startEngine() {
  if (engineAudio) return
  const src = packSound('engine')
  if (!src) return // no pack, no engine sound
  engineAudio = new Audio(src)
  engineAudio.loop = true
  engineAudio.volume = 0.08
  engineAudio.play().catch(() => {
    /* autoplay policy — starts on the first interaction */
  })
}

export function installAudio() {
  window.addEventListener('keydown', (e) => {
    if (e.repeat || (e.target as HTMLElement).tagName === 'INPUT') return
    startEngine()
    if (e.code === 'KeyH' && !muted) {
      const src = packSound('horn')
      if (src) {
        const h = new Audio(src)
        h.volume = 0.85
        h.play().catch(() => {})
      }
    }
    if (e.code === 'KeyM') {
      muted = !muted
      if (engineAudio) engineAudio.muted = muted
    }
  })
  window.addEventListener('pointerdown', startEngine)

  setInterval(() => {
    if (!engineAudio || muted) return
    const k = kmh()
    engineAudio.playbackRate = Math.max(0.65, Math.min(2.3, 0.72 + k / 65))
    engineAudio.volume = k > 0.5 ? 0.3 : 0.1
  }, 120)
}
