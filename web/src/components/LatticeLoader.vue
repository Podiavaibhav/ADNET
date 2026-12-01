<script setup lang="ts">
import { computed, ref, onMounted, onBeforeUnmount, watch } from 'vue'

const props = defineProps<{
  label?: string
  doneLabel?: string
  errorLabel?: string
  status?: 'working' | 'done' | 'error'
  pattern?: string | { cells: (number | null)[]; loop?: number; scale?: number; lit?: number }
  grid?: 3 | 4
  shape?: 'square' | 'round'
  color?: string
  doneColor?: string
  errorColor?: string
  cellSize?: number
  gap?: number
  fontSize?: number
  step?: number
  idleOpacity?: number
  glow?: boolean
  glowColor?: string
  showTimer?: boolean
  elapsed?: number
  className?: string
  style?: any
}>()

const emits = defineEmits<{
  (e: 'update:status', value: string): void
}>()

const n = computed(() => (props.grid === 4 ? 4 : 3))

const PATTERNS: Record<string, Record<number, any>> = {
  arrow: { 3: { cells: [1, 2, 3, 0, 1, 2, 1, 2, 3], loop: 7.2, scale: 1 } },
  dots: { 3: { cells: [0, 1, 2, 0, 1, 2, 0, 1, 2], loop: 3, scale: 2.4 } },
  ripple: { 3: { cells: [2, 1, 2, 1, 0, 1, 2, 1, 2], loop: 4.8, scale: 1.5 } },
  spiral: { 3: { cells: [0, 1, 2, 7, 8, 3, 6, 5, 4], loop: 9, scale: 1.2, lit: 0.35 } },
  orbit: {
    3: { cells: [0, 1, 2, 7, null, 3, 6, 5, 4], loop: 8, scale: 1.2 },
    4: { cells: [0, 1, 2, 3, 11, null, null, 4, 10, null, null, 5, 9, 8, 7, 6], loop: 6, scale: 1.2, lit: 0.45 }
  },
  snake: {
    3: { cells: [0, 1, 2, 5, 4, 3, 6, 7, 8], loop: 9, scale: 1, lit: 0.35 },
    4: { cells: [0, 1, 2, 3, 7, 6, 5, 4, 8, 9, 10, 11, 15, 14, 13, 12], loop: 16, scale: 1, lit: 0.25 }
  },
  sweep: { 4: { cells: [0, 1, 2, 3, 1, 2, 3, 4, 2, 3, 4, 5, 3, 4, 5, 6], loop: 5, scale: 1, lit: 0.45 } },
  spin: { 4: { cells: [0, 0, 1, 1, 0, 0, 1, 1, 3, 3, 2, 2, 3, 3, 2, 2], loop: 4, scale: 1.6, lit: 0.35 } },
  rain: { 4: { cells: [0, 2, 1, 3, 1, 3, 2, 4, 2, 4, 3, 5, 3, 5, 4, 6], loop: 4, scale: 1.2, lit: 0.35 } },
  pulse: { 4: { cells: [2, 1, 1, 2, 1, 0, 0, 1, 1, 0, 0, 1, 2, 1, 1, 2], loop: 2.4, scale: 2.5, lit: 0.45 } }
}
const DEFAULT_PATTERN: Record<number, string> = { 3: 'orbit', 4: 'sweep' }
const MARKS: Record<number, { done: number[]; error: number[] }> = {
  3: { done: [2, 3, 5, 7], error: [0, 2, 4, 6, 8] },
  4: { done: [7, 8, 10, 13], error: [0, 3, 5, 6, 9, 10, 12, 15] }
}

const resolvePattern = (pattern: any, grid: number) => {
  if (typeof pattern === 'string') {
    const named = PATTERNS[pattern]
    return (named && named[grid]) || PATTERNS[DEFAULT_PATTERN[grid]][grid]
  }
  const cells = Array.from({ length: grid * grid }, (_, i) => pattern.cells[i] ?? null)
  const max = Math.max(0, ...cells.filter((v: any) => v != null))
  return { cells, loop: pattern.loop ?? max + 4.2, scale: pattern.scale ?? 1, lit: pattern.lit ?? 0.62 }
}

const pat = computed(() => resolvePattern(props.pattern ?? 'orbit', n.value))
const marks = computed(() => MARKS[n.value])
const d = computed(() => (props.step ?? 90) * pat.value.scale)
const cycle = computed(() => Math.round(pat.value.loop * d.value))

const fmt = (ds: number) => (ds < 600 ? `${(ds / 10).toFixed(1)}s` : `${Math.floor(ds / 600)}m ${((ds % 600) / 10).toFixed(1)}s`)
const spoken = (ds: number) =>
  ds < 600
    ? `${(ds / 10).toFixed(1)} seconds`
    : `${Math.floor(ds / 600)} minutes ${((ds % 600) / 10).toFixed(1)} seconds`

const status = computed(() => props.status ?? 'working')
const mark = ref('done')
watch(status, (s: any) => {
  if (s !== 'working') mark.value = s
})
const dsRef = ref(0)
const timerText = ref('0.0s')
const announce = ref('Thinking, in progress')

let intervalId: ReturnType<typeof setInterval> | null = null
onMounted(() => {
  if (props.elapsed != null) {
    dsRef.value = Math.round(props.elapsed * 10)
    timerText.value = fmt(dsRef.value)
    return
  }
  if (status.value !== 'working') return
  const startedAt = performance.now()
  dsRef.value = 0
  timerText.value = fmt(0)
  intervalId = setInterval(() => {
    dsRef.value = Math.floor((performance.now() - startedAt) / 100)
    timerText.value = fmt(dsRef.value)
  }, 100)
})
onBeforeUnmount(() => {
  if (intervalId) clearInterval(intervalId)
})
watch(status, (s: any) => {
  if (s === 'working') {
    announce.value = `${props.label ?? 'Thinking'}, in progress`
  } else {
    announce.value = `${s === 'done' ? (props.doneLabel ?? 'Done in') : (props.errorLabel ?? 'Failed after')}${props.showTimer !== false ? ` ${spoken(dsRef.value)}` : ''}`
  }
})

const gridStyle = computed(() => ({
  '--ll-n': n.value,
  '--ll-cell': `${props.cellSize ?? 6}px`,
  '--ll-gap': `${props.gap ?? 2}px`,
  '--ll-font': `${props.fontSize ?? 14}px`,
  '--ll-color': props.color ?? 'currentColor',
  '--ll-mark': status.value === 'error' ? (props.errorColor ?? '#ef4444') : (props.doneColor ?? '#22c55e'),
  '--ll-idle': props.idleOpacity ?? 0.15,
  '--ll-glow': props.glowColor || props.color || 'currentColor',
  '--ll-mark-glow': props.glowColor || (status.value === 'error' ? (props.errorColor ?? '#ef4444') : (props.doneColor ?? '#22c55e')),
  '--ll-cycle': `${cycle.value}ms`,
  '--ll-peak': 1,
}))

const gridClass = computed(() => `lattice-loader lattice-loader--${props.shape ?? 'round'}${props.className ? ' ' + props.className : ''}`)
const dataGlow = computed(() => (props.glow ? '' : undefined))
const dataStatus = computed(() => status.value)
const dataShape = computed(() => props.shape ?? 'round')

const litValue = (lit: number | undefined) => {
  if (!lit || lit === 0.62) return undefined
  return Math.round(lit * 100)
}

const cells = computed(() => pat.value.cells)
const marksArr = computed(() => marks.value)
const markCells = computed(() => cells.value.map((_: any, i: number) => marksArr.value[mark.value as 'done' | 'error']?.includes(i)))

const holeCheck = (unit: any) => unit == null
const litAttr = (lit: number | undefined) => litValue(lit)
const delayStyle = (unit: any) => (unit == null ? undefined : { animationDelay: `${Math.round(unit * d.value)}ms` })
</script>

<template>
  <span
    role="status"
    :class="gridClass"
    :data-status="dataStatus"
    :data-shape="dataShape"
    :data-glow="dataGlow"
    :style="gridStyle"
  >
    <span class="lattice-loader__grid" aria-hidden="true">
      <span class="lattice-loader__layer lattice-loader__run">
        <span
          v-for="(unit, i) in cells"
          :key="i"
          class="lattice-loader__cell"
          :data-hole="holeCheck(unit) ? '' : undefined"
          :data-lit="litAttr(pat.lit)"
          :style="delayStyle(unit)"
        />
      </span>
      <span class="lattice-loader__layer lattice-loader__mark">
        <span
          v-for="(_, i) in cells"
          :key="`m-${i}`"
          class="lattice-loader__cell"
          :data-on="markCells[i] ? '' : undefined"
        />
      </span>
    </span>
    <span class="lattice-loader__label" aria-hidden="true">
      <span class="lattice-loader__text" :data-active="status === 'working' ? '' : undefined">
        {{ props.label ?? 'Thinking' }}
      </span>
      <span class="lattice-loader__text" :data-active="status === 'done' ? '' : undefined">
        {{ props.doneLabel ?? 'Done in' }}
      </span>
      <span class="lattice-loader__text" :data-active="status === 'error' ? '' : undefined">
        {{ props.errorLabel ?? 'Failed after' }}
      </span>
    </span>
    <span v-if="props.showTimer !== false" ref="timerRef" class="lattice-loader__timer" aria-hidden="true">
      {{ timerText }}
    </span>
    <span class="lattice-loader__sr">{{ announce }}</span>
  </span>
</template>

<style scoped>
.lattice-loader {
  --ll-n: 3;
  --ll-cell: 6px;
  --ll-gap: 2px;
  --ll-font: 14px;
  --ll-color: currentColor;
  --ll-mark: #22c55e;
  --ll-idle: 0.15;
  --ll-glow: currentColor;
  --ll-mark-glow: #22c55e;
  --ll-peak: 1;
  --ll-cycle: 864ms;
  --ll-ease-out: cubic-bezier(0.23, 1, 0.32, 1);
  --ll-ease-in-out: cubic-bezier(0.77, 0, 0.175, 1);

  position: relative;
  display: inline-flex;
  align-items: center;
  gap: calc(var(--ll-font) * 0.625);
  font-family: inherit;
  font-size: var(--ll-font);
  line-height: 1;
}

.lattice-loader__grid { display: grid; flex: none; }
.lattice-loader__layer { grid-area: 1 / 1; display: grid; grid-template-columns: repeat(var(--ll-n), var(--ll-cell)); gap: var(--ll-gap); }
.lattice-loader__cell { width: var(--ll-cell); height: var(--ll-cell); border-radius: max(1px, calc(var(--ll-cell) * 0.25)); background: var(--ll-color); opacity: var(--ll-idle); }
.lattice-loader[data-shape='round'] .lattice-loader__cell { border-radius: 50%; }
.lattice-loader[data-glow] .lattice-loader__run .lattice-loader__cell:not([data-hole]) { box-shadow: 0 0 calc(var(--ll-cell) * 1.2) calc(var(--ll-cell) * 0.12) var(--ll-glow); }
.lattice-loader[data-glow] .lattice-loader__mark .lattice-loader__cell[data-on] { box-shadow: 0 0 calc(var(--ll-cell) * 1.2) calc(var(--ll-cell) * 0.12) var(--ll-mark-glow); }
.lattice-loader__run { transition: opacity 200ms ease; }
.lattice-loader__run .lattice-loader__cell { animation: lattice-on var(--ll-cycle) var(--ll-ease-in-out) infinite; }
.lattice-loader__run .lattice-loader__cell[data-lit='45'] { animation-name: lattice-on-45; }
.lattice-loader__run .lattice-loader__cell[data-lit='35'] { animation-name: lattice-on-35; }
.lattice-loader__run .lattice-loader__cell[data-lit='25'] { animation-name: lattice-on-25; }
.lattice-loader__run .lattice-loader__cell[data-hole] { animation: none; opacity: calc(var(--ll-idle) * 0.47); }
.lattice-loader__mark { opacity: 0; transform: scale(0.9); transform-origin: center; transition: opacity 160ms var(--ll-ease-out), transform 160ms var(--ll-ease-out); }
.lattice-loader__mark .lattice-loader__cell { transition: opacity 200ms ease, background-color 200ms ease; }
.lattice-loader__mark .lattice-loader__cell[data-on] { background: var(--ll-mark); opacity: var(--ll-peak); }
.lattice-loader:not([data-status='working']) .lattice-loader__run { opacity: 0; }
.lattice-loader:not([data-status='working']) .lattice-loader__run .lattice-loader__cell { animation-play-state: paused; }
.lattice-loader:not([data-status='working']) .lattice-loader__mark { opacity: 1; transform: none; transition: opacity 200ms ease, transform 200ms var(--ll-ease-out); }
.lattice-loader__label { position: relative; display: inline-block; font-weight: 500; }
.lattice-loader__text { position: absolute; top: 0; left: 0; white-space: nowrap; opacity: 0; filter: blur(2px); transition: opacity 200ms ease, filter 200ms ease; }
.lattice-loader__text[data-active] { position: static; opacity: 1; filter: blur(0); }
.lattice-loader__timer { font-family: ui-monospace, SFMono-Regular, Menlo, monospace; font-size: calc(var(--ll-font) * 0.875); font-variant-numeric: tabular-nums; opacity: 0.6; }
.lattice-loader__sr { position: absolute; width: 1px; height: 1px; margin: -1px; padding: 0; border: 0; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }
@keyframes lattice-on { 0%, 100% { opacity: var(--ll-idle); } 18%, 42% { opacity: var(--ll-peak); } 62% { opacity: var(--ll-idle); } }
@keyframes lattice-on-45 { 0%, 100% { opacity: var(--ll-idle); } 13%, 31% { opacity: var(--ll-peak); } 45% { opacity: var(--ll-idle); } }
@keyframes lattice-on-35 { 0%, 100% { opacity: var(--ll-idle); } 10%, 24% { opacity: var(--ll-peak); } 35% { opacity: var(--ll-idle); } }
@keyframes lattice-on-25 { 0%, 100% { opacity: var(--ll-idle); } 7%, 17% { opacity: var(--ll-peak); } 25% { opacity: var(--ll-idle); } }
@media (prefers-reduced-motion: reduce) { .lattice-loader__run { --ll-peak: 0.7; } .lattice-loader__run .lattice-loader__cell { animation-delay: 0ms !important; animation-duration: 1400ms !important; } .lattice-loader .lattice-loader__mark { transform: none; } .lattice-loader .lattice-loader__text { filter: none; } }
</style>
