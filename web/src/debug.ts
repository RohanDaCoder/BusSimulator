// ?debug=1 — verbose JS-side logging + the wasm debug bridge.
export const debugMode = new URLSearchParams(location.search).has('debug')

export const dbg = (...args: unknown[]) => {
  if (debugMode) console.log('%c[debug:js]', 'color:#7fd1ff', ...args)
}

export function logBootDiagnostics() {
  if (!debugMode) return
  console.log('%c=== BUS SIMULATOR DEBUG MODE ===', 'color:#ffd75e;font-weight:bold')
  console.log('UA', navigator.userAgent)
  console.log(
    'viewport',
    `${innerWidth}x${innerHeight}`,
    'dpr',
    devicePixelRatio,
    'cores',
    navigator.hardwareConcurrency || '?',
  )
  console.log(
    'DecompressionStream',
    typeof DecompressionStream,
    '| IndexedDB',
    !!indexedDB,
    '| WebAudio',
    !!(
      window.AudioContext ||
      (window as unknown as { webkitAudioContext?: unknown }).webkitAudioContext
    ),
  )
}
