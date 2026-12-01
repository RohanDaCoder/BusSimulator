import { defineConfig } from 'vite'

// The site lives at https://…/BusSimulator/ (a gh-pages sub-path), so all
// asset URLs must stay relative.
export default defineConfig({
  base: './',
  build: {
    outDir: '../dist',
    emptyOutDir: true,
    assetsInlineLimit: 0, // the 45 MB wasm stays a file, never a data URL
    chunkSizeWarningLimit: 60000,
  },
})
