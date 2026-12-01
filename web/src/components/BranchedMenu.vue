<script setup lang="ts">
import { computed, ref } from 'vue'

export interface BranchedMenuChild {
  value: string
  label: string
  icon?: any
}

export interface BranchedMenuItem {
  label: string
  children?: BranchedMenuChild[]
  value?: string
}

const props = withDefaults(defineProps<{
  items?: BranchedMenuItem[]
  defaultOpen?: number | number[]
  defaultActive?: string
  color?: string
  accentColor?: string
  lineColor?: string
  width?: number
  rowHeight?: number
  indent?: number
  trunk?: number
  radius?: number
  lineWidth?: number
  fontSize?: number
  drawDuration?: number
  foldDuration?: number
  className?: string
}>(), {
  defaultOpen: 0,
  defaultActive: '',
  color: '#f5f5f5',
  accentColor: '#f5f5f5',
  lineColor: '#3f3f46',
  width: 240,
  rowHeight: 36,
  indent: 40,
  trunk: 14,
  radius: 10,
  lineWidth: 1.5,
  fontSize: 14,
  drawDuration: 400,
  foldDuration: 300,
  className: '',
})

const emit = defineEmits<{
  (e: 'select', value: string, item: BranchedMenuChild | BranchedMenuItem): void
  (e: 'toggle', index: number, open: boolean): void
}>()


function toSet(open: number | number[]): Set<number> {
  if (Array.isArray(open)) return new Set(open)
  return open >= 0 ? new Set([open]) : new Set()
}

const open = ref<Set<number>>(toSet(props.defaultOpen))
const defaultActiveValue = computed(() => {
  if (props.defaultActive) return props.defaultActive
  const idx = props.items?.findIndex((it, i) => it.children && toSet(props.defaultOpen).has(i))
  const item = idx !== undefined && idx >= 0 ? props.items?.[idx] : undefined
  return item?.children?.[0]?.value ?? ''
})
const active = ref<string>(defaultActiveValue.value)

const activeSection = computed(() => {
  return props.items?.findIndex((it) => it.children?.some((k) => k.value === active.value)) ?? -1
})
const markerShown = computed(() => activeSection.value >= 0 && open.value.has(activeSection.value))
const markerTop = computed(() => {
  if (!markerShown.value) return '-1px'
  const item = props.items?.[activeSection.value]
  if (!item?.children) return '-1px'
  const k = item.children.findIndex((c: any) => c.value === active.value)
  return `${k * props.rowHeight + 6 + props.rowHeight / 2 - 8}px`
})

function select(value: string, item: BranchedMenuChild | BranchedMenuItem) {
  active.value = value
  emit('select', value, item)
}

function toggle(i: number) {
  const next = new Set(open.value)
  const isOpen = !next.has(i)
  if (isOpen) next.add(i)
  else next.delete(i)
  open.value = next
  emit('toggle', i, isOpen)
}

const r = computed(() => Math.min(props.radius, props.rowHeight / 2 - 2))
const endX = computed(() => props.indent - 8)
const rowY = (k: number) => 6 + k * props.rowHeight + props.rowHeight / 2
const branch = (k: number) =>
  `M ${props.trunk} ${rowY(k) - r.value} A ${r.value} ${r.value} 0 0 0 ${props.trunk + r.value} ${rowY(k)} H ${endX.value}`
const reach = (k: number) =>
  `M ${props.trunk} 0 V ${rowY(k) - r.value} A ${r.value} ${r.value} 0 0 0 ${props.trunk + r.value} ${rowY(k)} H ${endX.value}`
const length = (k: number) => rowY(k) - r.value + (Math.PI * r.value) / 2 + (endX.value - props.trunk - r.value)


</script>

<template>
  <nav
    class="branched-menu"
    :class="className"
    :style="{
      '--bm-w': `${width}px`,
      '--bm-ink': color,
      '--bm-accent': accentColor,
      '--bm-line': lineColor,
      '--bm-font': `${fontSize}px`,
      '--bm-row': `${rowHeight}px`,
      '--bm-indent': `${indent}px`,
      '--bm-line-w': lineWidth,
      '--bm-draw': `${drawDuration}ms`,
      '--bm-fold': `${foldDuration}ms`,
    }"
  >
    <span
      class="branched-menu__marker"
      :class="{ 'branched-menu__marker--on': markerShown }"
      :style="{ top: markerTop }"
      aria-hidden="true"
    />
    <div v-for="(item, i) in items" :key="item.value ?? item.label" class="branched-menu__section" :data-open="open.has(i) ? '' : undefined">
      <button
        type="button"
        class="branched-menu__head"
        :aria-expanded="item.children ? open.has(i) : undefined"
        :aria-current="!item.children && (item.value ?? item.label) === active ? 'true' : undefined"
        :data-active="!item.children && (item.value ?? item.label) === active ? '' : undefined"
        @click="item.children ? toggle(i) : select(item.value ?? item.label, item)"
      >
        {{ item.label }}
      </button>
      <div v-if="item.children" class="branched-menu__body">
        <div class="branched-menu__fold">
          <div class="branched-menu__tree" :style="{ height: `${6 * 2 + item.children.length * rowHeight}px` }">
            <svg class="branched-menu__lines" :width="indent" :height="6 * 2 + item.children.length * rowHeight" aria-hidden="true">
              <path class="branched-menu__base" :d="`M ${trunk} 0 V ${rowY(item.children.length - 1) - r}`" />
              <path v-for="(kid, k) in item.children" :key="kid.value" class="branched-menu__base" :d="branch(k)" />
              <path
                v-for="(kid, k) in item.children"
                :key="'r' + kid.value"
                class="branched-menu__reach"
                :d="reach(k)"
                :style="{ strokeDasharray: length(k), strokeDashoffset: kid.value === active ? 0 : length(k) }"
              />
            </svg>
            <button
              v-for="kid in item.children"
              :key="kid.value"
              type="button"
              class="branched-menu__item"
              :aria-current="kid.value === active ? 'true' : undefined"
              :data-active="kid.value === active ? '' : undefined"
              :tabindex="open.has(i) ? 0 : -1"
              @click="select(kid.value, kid)"
            >
              <span v-if="kid.icon" class="branched-menu__icon" aria-hidden="true">
                <component :is="kid.icon" :size="16" aria-hidden="true" />
              </span>
              <span class="branched-menu__label">{{ kid.label }}</span>
            </button>
          </div>
        </div>
      </div>
    </div>
  </nav>
</template>

<style scoped>
.branched-menu {
  --bm-w: 240px;
  --bm-ink: #f5f5f5;
  --bm-accent: #f5f5f5;
  --bm-line: #3f3f46;
  --bm-font: 14px;
  --bm-row: 36px;
  --bm-indent: 40px;
  --bm-line-w: 1.5;
  --bm-draw: 400ms;
  --bm-fold: 300ms;
  --bm-ease-out: cubic-bezier(0.23, 1, 0.32, 1);
  --bm-muted: color-mix(in srgb, var(--bm-ink) 55%, transparent);

  position: relative;
  display: flex;
  flex-direction: column;
  width: fit-content;
  max-width: min(var(--bm-w), 100%);
  padding-left: 14px;
  color: var(--bm-ink);
  font-family: inherit;
  font-size: var(--bm-font);
  line-height: 1.2;
}

.branched-menu::before {
  content: '';
  position: absolute;
  top: 8px;
  bottom: 0;
  left: 0;
  width: 2px;
  border-radius: 1px;
  background: linear-gradient(to bottom, var(--bm-line) 0%, var(--bm-line) 55%, transparent 100%);
}

.branched-menu__marker {
  position: absolute;
  top: -1px;
  left: 0;
  z-index: 1;
  width: 2px;
  height: 16px;
  border-radius: 1px;
  background: var(--bm-accent);
  opacity: 0;
  transition: top 220ms var(--bm-ease-out), opacity 150ms ease;
}
.branched-menu__marker--on { opacity: 1; }

.branched-menu__section { display: flex; flex-direction: column; }
.branched-menu__head {
  display: block;
  margin: 0;
  padding: 9px 0;
  border: 0;
  background: none;
  color: var(--bm-muted);
  font: inherit;
  font-size: calc(var(--bm-font) + 1px);
  font-weight: 500;
  text-align: left;
  cursor: pointer;
  outline: none;
  transition: color 200ms ease;
}
.branched-menu__section[data-open] .branched-menu__head,
.branched-menu__head[data-active] { color: var(--bm-ink); }
.branched-menu__head:hover { color: var(--bm-ink); }

.branched-menu__body { display: grid; grid-template-rows: 0fr; transition: grid-template-rows var(--bm-fold) var(--bm-ease-out); }
.branched-menu__section[data-open] .branched-menu__body { grid-template-rows: 1fr; }
.branched-menu__fold { min-height: 0; overflow: hidden; }
.branched-menu__tree { position: relative; padding: 6px 0; box-sizing: border-box; }
.branched-menu__lines { position: absolute; top: 0; left: 0; overflow: visible; opacity: 0; pointer-events: none; transition: opacity 200ms ease; }
.branched-menu__section[data-open] .branched-menu__lines { opacity: 1; transition: opacity 250ms ease 100ms; }
.branched-menu__base, .branched-menu__reach { fill: none; stroke-width: var(--bm-line-w); stroke-linecap: round; stroke-linejoin: round; }
.branched-menu__base { stroke: var(--bm-line); }
.branched-menu__reach { stroke: var(--bm-accent); transition: stroke-dashoffset var(--bm-draw) var(--bm-ease-out); }
.branched-menu__item { display: flex; align-items: center; gap: 8px; width: 100%; height: var(--bm-row); margin: 0; padding: 0 0 0 var(--bm-indent); border: 0; background: none; color: var(--bm-muted); font: inherit; text-align: left; cursor: pointer; outline: none; box-sizing: border-box; transition: color 200ms ease; }
.branched-menu__item:hover { color: var(--bm-ink); }
.branched-menu__item[data-active] { color: var(--bm-accent); font-weight: 500; }
.branched-menu__icon { display: inline-flex; flex: none; }
.branched-menu__label { white-space: nowrap; }
</style>
