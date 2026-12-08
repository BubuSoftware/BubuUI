// JS glue for the vello_webgpu WASM bridge.
// Build with wasm-bindgen and copy the generated vello_webgpu.js/.wasm next to
// this file in the host page's static assets.
import initWasm, { create_renderer } from './vello_webgpu.js';

let renderer = null;
let ready = null;

export function init(canvasId) {
  if (!ready) {
    ready = (async () => {
      await initWasm();
      renderer = await create_renderer(canvasId);
    })();
  }
  return ready;
}

export function resize(width, height) {
  if (renderer) renderer.resize(width, height);
}

export function render(bytes) {
  if (renderer) renderer.render(bytes);
}

// Also publish on globalThis for hosts using IJSRuntime instead of JSImport.
globalThis.velloWeb = { init, resize, render };
