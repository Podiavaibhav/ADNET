<template>
  <div ref="containerRef" class="pixel-snow-container" :class="className" :style="{ ...style }">
    <canvas ref="canvasRef" class="pixel-snow-canvas" aria-hidden="true"></canvas>
  </div>
</template>

<script setup lang="ts">
import { onMounted, onUnmounted, ref, watch } from 'vue'

const props = withDefaults(defineProps<{
  color?: string
  density?: number
  speed?: number
  wind?: number
  flakeSize?: number
  pixelSize?: number
  opacity?: number
  accumulated?: boolean
  mouseInteraction?: boolean
  paused?: boolean
  dpr?: number
  className?: string
  style?: Record<string, any>
}>(), {
  color: () => '#ffffff',
  density: () => 0.3,
  speed: () => 0.5,
  wind: () => 0.1,
  flakeSize: () => 1,
  pixelSize: () => 3,
  opacity: () => 0.6,
  accumulated: () => false,
  mouseInteraction: () => true,
  paused: () => false,
  className: () => '',
  style: () => ({}),
})

const canvasRef = ref<HTMLCanvasElement | null>()
const containerRef = ref<HTMLElement | null>()

// Snowflake data - simple type
type Flake = {
  x: number
  y: number
  size: number
  speed: number
  wind: number
  sway: number
  alpha: number
  color: string
}

const flakes = ref<Flake[]>([])
const animationFrame = ref<number | null>(null)
const isVisible = ref(true)

// Initialize snow on mount
onMounted(() => {
  const container = containerRef.value
  if (!container) return

  const canvas = canvasRef.value
  if (!canvas) return

  // Set up canvas size
  const resize = () => {
    const width = Math.max(1, container.clientWidth)
    const height = Math.max(1, container.clientHeight)
    const ratio = Math.min(props.dpr || window.devicePixelRatio || 1, 2)
    canvas.width = Math.max(1, Math.round(width * ratio))
    canvas.height = Math.max(1, Math.round(height * ratio))
    render()
  }

  resize()
  window.addEventListener('resize', resize)

  // Initialize flakes
  const initFlakes = () => {
    const count = Math.max(1, Math.round((canvas.width * canvas.height * props.density) / 2000))
    flakes.value = []
    for (let i = 0; i < count; i++) {
      flakes.value.push({
        x: Math.random() * canvas.width,
        y: Math.random() * canvas.height - canvas.height,
        size: Math.max(2, Math.min(6, props.flakeSize + Math.random() * 2)),
        speed: Math.max(20, props.speed * 60 + Math.random() * 20),
        wind: Math.max(-3, Math.min(3, props.wind * 30 + (Math.random() - 0.5) * 2)),
        sway: Math.random() * Math.PI * 2,
        alpha: 0.3 + Math.random() * 0.4,
        color: props.color || '#ffffff'
      })
    }
  }

  initFlakes()

  // Animation loop
  const animate = (now: number) => {
    const dt = now - (animationFrame.value || now)
    animationFrame.value = now

    if (!props.paused && isVisible.value) {
      // Update flake positions
      flakes.value.forEach((flake: Flake) => {
        flake.y += flake.speed * dt / 1000
        flake.x += flake.wind * dt / 1000

        // Sway effect
        flake.sway += dt / 2000
        flake.x += Math.sin(flake.sway) * 0.5

        // Reset if off screen
        if (flake.y > canvas.height) {
          flake.y = -flake.size
          flake.x = Math.random() * canvas.width
        }
      })
    }

    render()
    animationFrame.value = requestAnimationFrame(animate)
  }

  // Start animation unless paused
  if (!props.paused) {
    animationFrame.value = requestAnimationFrame(animate)
  }

  // Visibility handling
  const handleVisibility = () => {
    isVisible.value = !document.hidden
    if (!document.hidden && !props.paused) {
      animationFrame.value = requestAnimationFrame(animate)
    }
  }

  document.addEventListener('visibilitychange', handleVisibility)

  // Click to interact
  const handleClick = (e: MouseEvent) => {
    if (!props.mouseInteraction) return
    // Simple interaction: push flakes away from cursor
    const rect = canvas.getBoundingClientRect()
    const clickX = e.clientX - rect.left
    const clickY = e.clientY - rect.top

    flakes.value.forEach((flake: Flake) => {
      const dx = flake.x - clickX
      const dy = flake.y - clickY
      const dist = Math.hypot(dx, dy)
      if (dist > 0 && dist < 200) {
        const force = (200 - dist) / 200
        flake.x += (dx / dist) * force * 50
        flake.y += (dy / dist) * force * 50
      }
    })
  }

  canvas.addEventListener('click', handleClick)
})

onUnmounted(() => {
  if (animationFrame.value) {
    cancelAnimationFrame(animationFrame.value)
  }
  window.removeEventListener('resize', () => {})
  document.removeEventListener('visibilitychange', () => {})
  if (canvasRef.value) {
    canvasRef.value.removeEventListener('click', () => {})
  }
})

// Render the snow using 2D canvas context
const render = () => {
  const canvas = canvasRef.value
  if (!canvas) return

  const ctx = canvas.getContext('2d')
  if (!ctx) return

  const width = canvas.width
  const height = canvas.height

  // Clear canvas (transparent background so content is visible)
  ctx.clearRect(0, 0, width, height)

  // Draw flakes
  ctx.save()
  ctx.globalAlpha = Math.max(0, Math.min(1, props.opacity || 0.6))

  flakes.value.forEach((flake: Flake) => {
    const x = flake.x
    const y = flake.y
    const size = flake.size
    const color = flake.color || '#ffffff'
    const alpha = flake.alpha

    ctx.fillStyle = color
    ctx.globalAlpha = alpha

    // Draw simple snowflake as a small filled circle
    ctx.beginPath()
    const radius = Math.max(1, size / 2)
    ctx.arc(x, y, radius, 0, Math.PI * 2)
    ctx.fill()
  })

  ctx.restore()
}

// Initial render when canvas changes
watch(() => canvasRef.value, (canvas) => {
  if (canvas) render()
}, { immediate: true })
</script>

<style scoped>
.pixel-snow-container {
  position: fixed;
  top: 0;
  left: 0;
  width: 100vw;
  height: 100vh;
  pointer-events: none;
  z-index: 0;
  overflow: hidden;
}

.pixel-snow-canvas {
  position: fixed;
  top: 0;
  left: 0;
  width: 100%;
  height: 100%;
  pointer-events: none;
}
</style>
