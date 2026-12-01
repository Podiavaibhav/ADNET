<template>
  <div ref="containerRef" class="galaxy-container" :class="className" :style="style">
    <canvas ref="canvasRef" class="galaxy-canvas" aria-hidden="true"></canvas>
  </div>
</template>

<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'

const props = withDefaults(defineProps<{
  focal?: [number, number]
  rotation?: [number, number]
  starSpeed?: number
  density?: number
  hueShift?: number
  disableAnimation?: boolean
  speed?: number
  mouseInteraction?: boolean
  glowIntensity?: number
  saturation?: number
  mouseRepulsion?: boolean
  repulsionStrength?: number
  twinkleIntensity?: number
  rotationSpeed?: number
  autoCenterRepulsion?: number
  transparent?: boolean
  lightMode?: boolean
  starColors?: string[]
  starSize?: number
  flareIntensity?: number
  layers?: number
  direction?: 'forward' | 'backward'
  clickWarp?: boolean
  intro?: boolean
  backgroundColor?: string
  opacity?: number
  dpr?: number
  className?: string
  style?: Record<string, any>
}>(), {
  focal: () => [0.5, 0.5],
  rotation: () => [1.0, 0.0],
  starSpeed: 0.5,
  density: 1,
  hueShift: 140,
  disableAnimation: false,
  speed: 1.0,
  mouseInteraction: true,
  glowIntensity: 0.3,
  saturation: 0.0,
  mouseRepulsion: true,
  repulsionStrength: 2,
  twinkleIntensity: 0.3,
  rotationSpeed: 0.1,
  autoCenterRepulsion: 0,
  transparent: true,
  lightMode: false,
  starColors: () => [],
  starSize: 1,
  flareIntensity: 1,
  layers: 4,
  direction: 'forward',
  clickWarp: true,
  intro: true,
  opacity: 1,
  className: '',
  style: () => ({}),
})

const containerRef = ref<HTMLElement | null>(null)
const canvasRef = ref<HTMLCanvasElement | null>(null)
let cleanup: (() => void) | null = null

onMounted(() => {
  const container = containerRef.value
  const canvas = canvasRef.value
  if (!container || !canvas) return

  const ctx = canvas.getContext('2d')
  if (!ctx) return

  const colors = props.starColors && props.starColors.length
    ? props.starColors
    : ['#4f9cf5', '#fb923c', '#2dd4bf', '#fbbf24']

  const density = Math.max(0.01, props.density ?? 1)
  const starCount = Math.floor(200 * density)
  const starSpeed = props.starSpeed ?? 0.5
  const speed = props.speed ?? 1.0
  const reduce = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false

  let raf = 0
  let time = 0
  let last = 0
  let alive = true

  const stars: Array<{ x: number; y: number; z: number; size: number; color: string }> = []
  for (let i = 0; i < starCount; i++) {
    stars.push({
      x: (Math.random() - 0.5) * 2,
      y: (Math.random() - 0.5) * 2,
      z: Math.random(),
      size: Math.random() * 2 + 0.5,
      color: colors[Math.floor(Math.random() * colors.length)],
    })
  }

  const resize = () => {
    const width = Math.max(1, container.clientWidth)
    const height = Math.max(1, container.clientHeight)
    const ratio = Math.min(props.dpr || window.devicePixelRatio || 1, 2)
    canvas.width = Math.max(1, Math.round(width * ratio))
    canvas.height = Math.max(1, Math.round(height * ratio))
  }

  const onResize = () => { resize() }
  const resizeObserver = new ResizeObserver(onResize)
  resizeObserver.observe(container)
  resize()

  const draw = (now: number) => {
    if (!alive) return
    const dt = last ? Math.min((now - last) / 1000, 0.05) : 1 / 60
    last = now
    time += dt * (reduce ? 0 : speed)

    const width = canvas.width
    const height = canvas.height
    ctx.clearRect(0, 0, width, height)

    if (props.backgroundColor) {
      ctx.fillStyle = props.backgroundColor
      ctx.fillRect(0, 0, width, height)
    }

    const cx = width / 2
    const cy = height / 2

    for (const star of stars) {
      if (reduce) {
        star.z = star.z
      } else {
        star.z -= dt * starSpeed * 0.1
        if (star.z <= 0) {
          star.z = 1
          star.x = (Math.random() - 0.5) * 2
          star.y = (Math.random() - 0.5) * 2
        }
      }

      const scale = 1 / star.z
      const x = cx + star.x * scale * width * 0.5
      const y = cy + star.y * scale * height * 0.5
      const size = star.size * scale * 0.5
      const alpha = Math.min(1, scale * 0.5) * (props.opacity ?? 1)

      if (x < 0 || x > width || y < 0 || y > height) continue

      ctx.globalAlpha = alpha
      ctx.fillStyle = star.color
      ctx.beginPath()
      ctx.arc(x, y, Math.max(0.5, size), 0, Math.PI * 2)
      ctx.fill()

      // Glow
      if (props.glowIntensity && props.glowIntensity > 0) {
        const glowSize = size * (1 + props.glowIntensity * 2)
        ctx.globalAlpha = alpha * props.glowIntensity * 0.3
        ctx.beginPath()
        ctx.arc(x, y, glowSize, 0, Math.PI * 2)
        ctx.fill()
      }
    }

    ctx.globalAlpha = 1
    raf = requestAnimationFrame(draw)
  }

  raf = requestAnimationFrame(draw)

  const onVisibility = () => {
    if (document.hidden) {
      cancelAnimationFrame(raf)
    } else {
      raf = requestAnimationFrame(draw)
    }
  }
  document.addEventListener('visibilitychange', onVisibility)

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
.galaxy-container {
  position: relative;
  width: 100%;
  height: 100%;
  overflow: hidden;
}
.galaxy-canvas {
  position: absolute;
  inset: 0;
  display: block;
  width: 100%;
  height: 100%;
}
</style>
