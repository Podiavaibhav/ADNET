<script setup lang="ts">
import { ref, computed, onBeforeUnmount } from 'vue'

const props = withDefaults(defineProps<{
  content?: any
  shortcut?: any
  side?: 'top' | 'bottom' | 'left' | 'right'
  delay?: number
  warmWindow?: number
  surfaceColor?: string
  inkColor?: string
  size?: 'sm' | 'md' | 'lg'
  radius?: number
  gap?: number
  arrow?: boolean
  popDuration?: number
  className?: string
}>(), {
  side: 'top',
  delay: 400,
  warmWindow: 300,
  surfaceColor: '#f5f5f5',
  inkColor: '#18181b',
  size: 'md',
  radius: 8,
  gap: 8,
  arrow: true,
  popDuration: 160,
  className: '',
})

const triggerRef = ref<HTMLElement | null>(null)
const visible = ref(false)
const pos = ref({ x: 0, y: 0 })
let timer: ReturnType<typeof setTimeout> | null = null

const sizes: Record<string, { font: number; px: number; py: number }> = {
  sm: { font: 11.5, px: 8, py: 5 },
  md: { font: 12.5, px: 10, py: 6 },
  lg: { font: 13.5, px: 12, py: 7 },
}
const preset = computed(() => sizes[props.size] || sizes.md)

function show() {
  if (timer) clearTimeout(timer)
  timer = setTimeout(() => {
    if (!triggerRef.value) return
    const rect = triggerRef.value.getBoundingClientRect()
    if (props.side === 'top') {
      pos.value = { x: rect.left + rect.width / 2, y: rect.top - props.gap }
    } else if (props.side === 'bottom') {
      pos.value = { x: rect.left + rect.width / 2, y: rect.bottom + props.gap }
    } else if (props.side === 'left') {
      pos.value = { x: rect.left - props.gap, y: rect.top + rect.height / 2 }
    } else {
      pos.value = { x: rect.right + props.gap, y: rect.top + rect.height / 2 }
    }
    visible.value = true
  }, props.delay)
}

function hide() {
  if (timer) clearTimeout(timer)
  visible.value = false
}

onBeforeUnmount(() => {
  if (timer) clearTimeout(timer)
})
</script>

<template>
  <span
    ref="triggerRef"
    class="warm-tooltip__trigger"
    :class="className"
    @mouseenter="show"
    @mouseleave="hide"
    @focus="show"
    @blur="hide"
  >
    <slot />
    <Teleport to="body">
      <span
        v-if="visible"
        
        class="warm-tooltip"
        :data-side="side"
        :style="{
          '--wt-surface': surfaceColor,
          '--wt-ink': inkColor,
          '--wt-radius': `${radius}px`,
          '--wt-font': `${preset.font}px`,
          left: `${pos.x}px`,
          top: `${pos.y}px`,
          transform: side === 'top' ? 'translate(-50%, -100%)' : side === 'bottom' ? 'translate(-50%, 0)' : side === 'left' ? 'translate(-100%, -50%)' : 'translate(0, -50%)',
        }"
      >
        <span class="warm-tooltip__box">
          <span class="warm-tooltip__text">
            <slot name="content">{{ content }}</slot>
            <kbd v-if="shortcut" class="warm-tooltip__kbd">{{ shortcut }}</kbd>
          </span>
          <span v-if="arrow" class="warm-tooltip__arrow" :data-side="side" />
        </span>
      </span>
    </Teleport>
  </span>
</template>

<style scoped>
.warm-tooltip__trigger {
  position: relative;
  display: inline-flex;
  vertical-align: middle;
  touch-action: manipulation;
  -webkit-touch-callout: none;
  -webkit-tap-highlight-color: transparent;
}
.warm-tooltip {
  position: fixed;
  z-index: 9999;
  display: block;
  pointer-events: none;
  font-family: inherit;
}
.warm-tooltip__box {
  position: relative;
  border-radius: var(--wt-radius);
  background: var(--wt-surface);
  color: var(--wt-ink);
  box-shadow: 0 1px 2px rgba(0, 0, 0, 0.12), 0 8px 24px -8px rgba(0, 0, 0, 0.45);
  padding: 6px 10px;
  font-size: var(--wt-font);
  font-weight: 500;
  line-height: 1.2;
  letter-spacing: -0.01em;
  white-space: nowrap;
  transform-origin: center bottom;
  animation: warm-pop 160ms cubic-bezier(0.23, 1, 0.32, 1);
}
.warm-tooltip__text {
  display: inline-flex;
  align-items: center;
  gap: 7px;
}
.warm-tooltip__kbd {
  display: inline-flex;
  align-items: center;
  height: 1.55em;
  padding: 0 0.45em;
  border-radius: 0.4em;
  background: color-mix(in srgb, var(--wt-ink) 9%, transparent);
  box-shadow: inset 0 -1px 0 color-mix(in srgb, var(--wt-ink) 12%, transparent);
  color: color-mix(in srgb, var(--wt-ink) 72%, transparent);
  font-family: inherit;
  font-size: 0.86em;
  font-weight: 500;
  letter-spacing: 0.02em;
  font-variant-numeric: tabular-nums;
}
.warm-tooltip__arrow {
  position: absolute;
  width: 8px;
  height: 8px;
  margin: -4px;
  border-radius: 2px;
  background: var(--wt-surface);
  transform: rotate(45deg);
}
.warm-tooltip__arrow[data-side='top'] { bottom: 1px; left: 50%; transform: translateX(-50%) rotate(45deg); }
.warm-tooltip__arrow[data-side='bottom'] { top: 1px; left: 50%; transform: translateX(-50%) rotate(45deg); }
.warm-tooltip__arrow[data-side='left'] { right: 1px; top: 50%; transform: translateY(-50%) rotate(45deg); }
.warm-tooltip__arrow[data-side='right'] { left: 1px; top: 50%; transform: translateY(-50%) rotate(45deg); }
@keyframes warm-pop {
  from { opacity: 0; transform: scale(0.94); filter: blur(4px); }
  to { opacity: 1; transform: scale(1); filter: blur(0); }
}
@media (prefers-reduced-motion: reduce) {
  .warm-tooltip__box { animation: none; }
}
</style>
