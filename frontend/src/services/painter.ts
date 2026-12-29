// Paints a canvas with a small program that runs on the graphics card.
export interface Painter {
  /** Fits the drawing to the canvas on screen; "most" caps its width. */
  size(scale: number, most: number): [number, number]
  draw(values: Record<string, number | [number, number]>): void
}

export function painter(canvas: HTMLCanvasElement, program: string, names: string[]): Painter | null {
  const gl = canvas.getContext('webgl', { alpha: true, antialias: false, depth: false, stencil: false, powerPreference: 'low-power' })
  if (!gl) return null
  const make = (type: number, text: string) => {
    const s = gl.createShader(type)!
    gl.shaderSource(s, text)
    gl.compileShader(s)
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s) ?? 'shader')
    return s
  }
  let at: Record<string, WebGLUniformLocation | null> = {}
  const build = () => {
    const p = gl.createProgram()!
    gl.attachShader(p, make(gl.VERTEX_SHADER, 'attribute vec2 a; void main() { gl_Position = vec4(a, 0., 1.); }'))
    gl.attachShader(p, make(gl.FRAGMENT_SHADER, program))
    gl.bindAttribLocation(p, 0, 'a')
    gl.linkProgram(p)
    if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p) ?? 'program')
    gl.useProgram(p)
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer())
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW)
    gl.enableVertexAttribArray(0)
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0)
    at = Object.fromEntries(names.map(n => [n, gl.getUniformLocation(p, n)]))
  }
  try { build() } catch (e) { console.warn('[painter]', (e as Error).message); return null }
  canvas.addEventListener('webglcontextlost', e => e.preventDefault())
  canvas.addEventListener('webglcontextrestored', () => { try { build() } catch { /* it stays as it was */ } })
  return {
    size(scale, most) {
      const k = Math.min(scale, most / Math.max(1, canvas.clientWidth))
      const w = Math.max(1, Math.round(canvas.clientWidth * k)), h = Math.max(1, Math.round(canvas.clientHeight * k))
      if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h }
      gl.viewport(0, 0, w, h)
      return [w, h]
    },
    draw(values) {
      for (const [n, v] of Object.entries(values)) {
        if (Array.isArray(v)) gl.uniform2f(at[n], v[0], v[1])
        else gl.uniform1f(at[n], v)
      }
      gl.drawArrays(gl.TRIANGLES, 0, 3)
    }
  }
}
