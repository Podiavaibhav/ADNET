<script setup lang="ts">
import { onMounted, onBeforeUnmount, ref, computed } from 'vue'

const props = withDefaults(defineProps<{
  columns?: number
  rowHeight?: number
  gap?: number
  radius?: number
  glowColor?: string
  enableBorderGlow?: boolean
  enableSpotlight?: boolean
  spotlightRadius?: number
  disableAnimations?: boolean
  className?: string
  style?: any
  items?: any[]
}>(), {
  columns: 4,
  rowHeight: 180,
  gap: 12,
  radius: 14,
  glowColor: '96, 165, 250',
  enableBorderGlow: true,
  enableSpotlight: true,
  spotlightRadius: 260,
  disableAnimations: false,
  className: '',
  items: () => [],
})

const cells = ref<HTMLElement[]>([])
const ready = ref(false)

let raf = 0
let pending: { x: number; y: number } | null = null
let inside = false
let rects: DOMRect[] = []
const margin = computed(() => props.spotlightRadius * 0.5)

function measure() {
  rects = cells.value.map((el) => (el ? el.getBoundingClientRect() : new DOMRect()))
}

function apply() {
  raf = 0
  if (!pending) return
  const p = pending
  cells.value.forEach((el, i) => {
    if (!el) return
    const r = rects[i]
    if (!r) return
    const x = p.x - r.left
    const y = p.y - r.top
    const insideCell = x >= 0 && y >= 0 && x <= r.width && y <= r.height
    const near = p.x > r.left - margin.value && p.x < r.right + margin.value && p.y > r.top - margin.value && p.y < r.bottom + margin.value
    el.style.setProperty('--mb-x', `${x.toFixed(1)}px`)
    el.style.setProperty('--mb-y', `${y.toFixed(1)}px`)
    el.style.setProperty('--mb-hot', insideCell ? '1' : '0')
    el.style.setProperty('--mb-near', near ? '1' : '0')
  })
}

function onMove(e: PointerEvent) {
  pending = { x: e.clientX, y: e.clientY }
  if (!inside) { inside = true; measure() }
  if (!raf) raf = requestAnimationFrame(apply)
}

function onLeave() {
  inside = false
  pending = null
  cells.value.forEach((el) => {
    if (!el) return
    el.style.setProperty('--mb-hot', '0')
    el.style.setProperty('--mb-near', '0')
  })
}

function setCell(el: HTMLElement | null, index: number) {
  if (el) cells.value[index] = el
}

onMounted(() => {
  requestAnimationFrame(() => { ready.value = true })
  window.addEventListener('resize', measure)
})
onBeforeUnmount(() => {
  window.removeEventListener('resize', measure)
  if (raf) cancelAnimationFrame(raf)
})
</script>

<template>
  <div
    ref="root"
    class="magic-bento"
    :class="[className, { 'magic-bento--ready': ready }]"
    :data-motion="disableAnimations ? undefined : 'motion'"
    :data-intro="!disableAnimations ? '' : undefined"
    @pointermove="onMove"
    @pointerleave="onLeave"
    :style="{
      '--mb-gap': `${gap}px`,
      '--mb-radius': `${radius}px`,
      '--mb-glow-rgb': glowColor,
      '--mb-spot-size': `${spotlightRadius}px`,
      '--mb-border-size': `${Math.round(spotlightRadius * 0.75)}px`,
      gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))`,
      gridAutoRows: `minmax(${rowHeight}px, auto)`,
      gap: `${gap}px`,
      ...style,
    }"
  >
    <div
      v-for="(item, index) in items"
      :key="item?.id ?? index"
      :ref="(el) => setCell(el as HTMLElement | null, index)"
      class="magic-bento__cell"
      :style="{
        gridColumn: `span ${Math.min(columns, Math.max(1, item?.colSpan ?? 1))}`,
        gridRow: `span ${Math.max(1, item?.rowSpan ?? 1)}`,
        '--mb-delay': `${index * 70}ms`,
      }"
    >
      <div class="magic-bento__card">
        <span v-if="enableSpotlight" class="magic-bento__light" />
        <div class="magic-bento__content">
          <slot name="card" :item="item" :index="index">
            <div v-if="item?.title" class="magic-bento__text">
              <h3 class="magic-bento__title">{{ item.title }}</h3>
              <p v-if="item?.description" class="magic-bento__description">{{ item.description }}</p>
            </div>
          </slot>
        </div>
        <span class="magic-bento__rim" />
        <span v-if="enableBorderGlow" class="magic-bento__border" />
      </div>
    </div>
  </div>
</template>

<style scoped>
.magic-bento {
  position: relative;
  box-sizing: border-box;
  display: grid;
  grid-auto-flow: row dense;
  width: 100%;
  color: var(--mb-ink, #f4f4f5);
  --mb-ink: #f4f4f5;
  --mb-muted: rgba(244, 244, 245, 0.6);
  --mb-faint: rgba(244, 244, 245, 0.3);
  --mb-line: rgba(244, 244, 245, 0.1);
  --mb-edge: rgba(255, 255, 255, 0.07);
  --mb-highlight: rgba(255, 255, 255, 0.06);
  --mb-surface: linear-gradient(180deg, #1a1820 0%, #121116 100%);
  --mb-shadow: 0 24px 48px -28px rgba(0, 0, 0, 0.85), 0 8px 18px -12px rgba(0, 0, 0, 0.6);
  --mb-glow-rgb: 96, 165, 250;
  --mb-hot: 0;
  --mb-near: 0;
  --mb-x: -999px;
  --mb-y: -999px;
  --mb-tx: 0px;
  --mb-ty: 0px;
  --mb-rx: 0deg;
  --mb-ry: 0deg;
  --mb-press: 1;
  -webkit-tap-highlight-color: transparent;
}

.magic-bento__cell {
  position: relative;
  min-width: 0;
  min-height: 0;
  --mb-delay: 0ms;
  opacity: 0;
  transform: translate3d(0, 16px, 0) scale(0.97);
  transition: opacity 420ms cubic-bezier(0.22, 1, 0.36, 1) var(--mb-delay),
    transform 760ms cubic-bezier(0.34, 1.4, 0.64, 1) var(--mb-delay);
}
.magic-bento--ready .magic-bento__cell {
  opacity: 1;
  transform: none;
}

.magic-bento__card {
  position: relative;
  box-sizing: border-box;
  display: flex;
  width: 100%;
  height: 100%;
  flex-direction: column;
  overflow: hidden;
  border-radius: var(--mb-radius);
  background: var(--mb-surface);
  box-shadow: var(--mb-shadow);
  color: var(--mb-ink);
  text-decoration: none;
  isolation: isolate;
  outline: none;
  transform: perspective(900px) translate3d(var(--mb-tx, 0px), var(--mb-ty, 0px), 0) rotateX(var(--mb-rx, 0deg)) rotateY(var(--mb-ry, 0deg)) scale(var(--mb-press, 1));
  user-select: none;
  -webkit-user-select: none;
}
.magic-bento__card:focus-visible { box-shadow: var(--mb-shadow), 0 0 0 2px rgba(244, 244, 245, 0.5); }
.magic-bento__light {
  position: absolute;
  inset: 0;
  z-index: 1;
  border-radius: inherit;
  background: radial-gradient(var(--mb-spot-size) circle at var(--mb-x, -999px) var(--mb-y, -999px), rgba(var(--mb-glow-rgb), calc(0.07 * var(--mb-hot, 0))) 0%, rgba(var(--mb-glow-rgb), 0) 100%);
  pointer-events: none;
}
.magic-bento__rim {
  position: absolute;
  inset: 0;
  z-index: 3;
  border-radius: inherit;
  box-shadow: inset 0 0 0 1px var(--mb-edge), inset 0 1px 0 var(--mb-highlight);
  pointer-events: none;
}
.magic-bento__border {
  position: absolute;
  inset: 0;
  z-index: 4;
  box-sizing: border-box;
  padding: 1px;
  border-radius: inherit;
  background: radial-gradient(var(--mb-border-size) circle at var(--mb-x, -999px) var(--mb-y, -999px), rgba(var(--mb-glow-rgb), calc(0.85 * var(--mb-near, 0))) 0%, rgba(var(--mb-glow-rgb), 0) 100%);
  -webkit-mask: linear-gradient(#000 0 0) content-box, linear-gradient(#000 0 0);
  -webkit-mask-composite: xor;
  mask: linear-gradient(#000 0 0) content-box exclude, linear-gradient(#000 0 0);
  pointer-events: none;
}
.magic-bento__content { position: relative; z-index: 2; box-sizing: border-box; display: flex; min-height: 0; flex: 1; flex-direction: column; gap: 12px; padding: 16px; }
.magic-bento__text { display: flex; flex-direction: column; gap: 4px; margin-top: auto; }
.magic-bento__title { margin: 0; color: var(--mb-ink); font-size: 15px; font-weight: 600; letter-spacing: -0.01em; line-height: 20px; }
.magic-bento__description { margin: 0; color: var(--mb-muted); font-size: 13px; line-height: 1.45; }
</style>
