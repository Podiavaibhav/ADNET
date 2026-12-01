<script setup lang="ts">
import { BarChart, LineChart, PieChart, FunnelChart, RadarChart, ScatterChart, TreemapChart } from 'echarts/charts'
import { GridComponent, LegendComponent, TooltipComponent, RadarComponent } from 'echarts/components'
import * as echarts from 'echarts/core'
import { CanvasRenderer } from 'echarts/renderers'
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'

echarts.use([BarChart, LineChart, PieChart, FunnelChart, RadarChart, ScatterChart, TreemapChart, GridComponent, TooltipComponent, LegendComponent, RadarComponent, CanvasRenderer])

const props = defineProps<{
  option: echarts.EChartsCoreOption
  height?: number
  summary: string
}>()

const element = ref<HTMLDivElement | null>(null)
let chart: echarts.ECharts | null = null
let observer: ResizeObserver | null = null

onMounted(() => {
  if (!element.value) return
  chart = echarts.init(element.value)
  chart.setOption(props.option)
  observer = new ResizeObserver(() => chart?.resize())
  observer.observe(element.value)
})

watch(
  () => props.option,
  (option) => {
    chart?.setOption(option, true)
  },
  { deep: true },
)

onBeforeUnmount(() => {
  observer?.disconnect()
  chart?.dispose()
  chart = null
})
</script>

<template>
  <figure class="min-w-0">
    <div ref="element" :style="{ height: `${height ?? 240}px` }" class="w-full" aria-hidden="true" />
    <figcaption class="sr-only">{{ summary }}</figcaption>
  </figure>
</template>
