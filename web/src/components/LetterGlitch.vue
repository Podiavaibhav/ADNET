<template>
  <div ref="containerRef" class="letter-glitch${className !== undefined ? ` ${className}` : ''}" :style="style">
    <canvas ref="canvasRef" class="letter-glitch-canvas" aria-hidden="true"></canvas>
  </div>
</template>

<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'

const props = defineProps<{
  glitchColors?: string[]
  baseColor?: string
  characters?: string
  fontFamily?: string
  fontSize?: number
  spacing?: number
  density?: number
  baseOpacity?: number
  glitchAmount?: number
  speed?: number
  smooth?: boolean
  interactive?: boolean
  cursorRadius?: number
  clickEffect?: 'tear' | 'burst' | 'none'
  flow?: number
  edgeFade?: number
  centerFade?: number
  intro?: boolean
  lightMode?: boolean
  backgroundColor?: string
  dpr?: number
  className?: string
  style?: Record<string, any>
}>()

// Compute effective values with fallbacks
const colors = props.glitchColors || ['#ffffff', '#61dca3']
const chars = props.characters || 'ABCDEFGHIJKLMNOPQRSTUVWXYZ!@#$&*()-_+=/[]{};:<>.,0123456789'
const fontSize = Math.max(6, props.fontSize ?? 14)
const spacing = Math.max(0, props.spacing ?? 0.6)
const density = Math.max(0, Math.min(1, props.density ?? 0.9))
const baseOpacity = Math.max(0, Math.min(1, props.baseOpacity ?? 0.16))
const glitchAmount = Math.max(0, Math.min(1, props.glitchAmount ?? 0.5))
const flow = Math.max(0, Math.min(1, props.flow ?? 0.5))
const intro = props.intro ?? true

const containerRef = ref<HTMLElement | null>(null)
const canvasRef = ref<HTMLCanvasElement | null>(null)
let cleanup: (() => void) | null = null

onMounted(() => {
  const container = containerRef.value
  const canvas = canvasRef.value
  if (!container || !canvas) return

  const ctx = canvas.getContext('2d')
  if (!ctx) return

  let raf = 0
  let time = 0
  let last = 0
  let alive = true

  const resize = () => {
    const width = Math.max(1, container.clientWidth)
    const height = Math.max(1, container.clientHeight)
    const ratio = Math.min(props.dpr || window.devicePixelRatio || 1, 2)
    canvas.width = Math.max(1, Math.round(width * ratio))
    canvas.height = Math.max(1, Math.round(height * ratio))
    canvas.style.width = `${width}px`
    canvas.style.height = `${height}px`
  }

  const draw = (now: number) => {
    if (!alive) return
    const dt = last ? Math.min((now - last) / 1000, 0.05) : 1 / 60
    last = now
    time += dt * (intro ? 1 : 0) // simplify: skip animation if not intro

    const width = canvas.width
    const height = canvas.height
    ctx.clearRect(0, 0, width, height)

    if (props.backgroundColor) {
      ctx.fillStyle = props.backgroundColor
      ctx.fillRect(0, 0, width, height)
    }

    ctx.font = `${fontSize}px ${props.fontFamily || 'monospace'}`
    ctx.textAlign = 'center'
    ctx.textBaseline = 'middle'

    const cols = Math.max(1, Math.floor(width / (fontSize * (1 + spacing))))
    const rows = Math.max(1, Math.floor(height / (fontSize * (1 + spacing))))

    for (let r = 0; r < rows; r++) {
      for (let c = 0; c < cols; c++) {
        const x = c * fontSize * (1 + spacing) + fontSize / 2
        const y = r * fontSize * (1 + spacing) + fontSize / 2

        if (Math.random() < density) {
          const char = chars[Math.floor(Math.random() * chars.length)]
          const opacity = baseOpacity * (0.8 + 0.2 * Math.sin(time * (0.5 + Math.random()) + r * 0.1 + c * 0.1))
          ctx.fillStyle = `rgba(255, 255, 255, ${opacity})`
          ctx.fillText(char, x, y)
        }

        if (Math.random() < glitchAmount * 0.05) {
          const char = chars[Math.floor(Math.random() * chars.length)]
          ctx.fillStyle = colors[Math.floor(Math.random() * colors.length)]
          ctx.fillText(char, x, y)
        }

        if (flow > 0) {
          const wave = Math.sin((r / Math.max(1, rows)) * Math.PI * 2 + time * 0.5) * flow * 0.5 + 0.5
          if (wave > 0.7) {
            const char = chars[Math.floor(Math.random() * chars.length)]
            ctx.fillStyle = `rgba(255, 255, 255, ${wave * 0.3})`
            ctx.fillText(char, x, y)
          }
        }
      }
    }

    raf = requestAnimationFrame(draw)
  }

  const onResize = () => { resize() }
  const resizeObserver = new ResizeObserver(onResize)
  resizeObserver.observe(container)
  resize()

  const onVisibility = () => {
    if (document.hidden) {
      cancelAnimationFrame(raf)
    } else {
      raf = requestAnimationFrame(draw)
    }
  }
  document.addEventListener('visibilitychange', onVisibility)

  raf = requestAnimationFrame(draw)

  cleanup = () => {
    alive = false
    cancelAnimationFrame(raf)
    resizeObserver.disconnect()
    document.removeEventListener('visibilitychange', onVisibility)
  }
})

onUnmounted(() => {
  cleanup?.()
  cleanup = null
})
</script>

<style scoped>
.letter-glitch {
  position: relative;
  width: 100%;
  height: 100%;
  overflow: hidden;
}
.letter-glitch-canvas {
  position: absolute;
  inset: 0;
  display: block;
  width: 100%;
  height: 100%;
}
</style>
