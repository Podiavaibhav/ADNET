<script setup lang="ts">
import { Send, Sparkles, Trash2 } from 'lucide-vue-next'
import { nextTick, ref, watch } from 'vue'

import { useAuthStore } from '@/stores/auth'
import LatticeLoader from '@/components/LatticeLoader.vue'
import EChart from '@/components/EChart.vue'
import { chatWithGroq, SYSTEM_PROMPT } from '@/lib/groq'
import type { GroqMessage } from '@/lib/groq'

interface ChatMessage {
  role: 'user' | 'assistant'
  text: string
  html?: string
  chart?: any
}

function renderMarkdown(text: string): string {
  return text
    .replace(/\*\*(.+?)\*\*/g, '<strong>$1</strong>')
    .replace(/\*(.+?)\*/g, '<em>$1</em>')
    .replace(/^### (.+)$/gm, '<span class="block text-sm font-semibold mt-3 mb-1">$1</span>')
    .replace(/^## (.+)$/gm, '<span class="block text-base font-semibold mt-3 mb-1">$1</span>')
    .replace(/^\d+\.\s/gm, (m) => `<br>${m}`)
    .replace(/^\* /gm, '<br>• ')
    .replace(/^- /gm, '<br>• ')
    .replace(/\n\n/g, '<br><br>')
    .replace(/\n/g, '<br>')
    .replace(/^(<br>)+/, '')
}

const auth = useAuthStore()

const messages = ref<ChatMessage[]>([])
const draft = ref('')
const busy = ref(false)
const error = ref('')
let controller: AbortController | null = null

const SERIES_COLORS = ['#4F7DF3', '#FBBF24', '#2DD4BF', '#F87171', '#A78BFA', '#FB923C']

const suggestions = [
  'How did we do in the last 30 days?',
  'Which campaigns are paused?',
  'Which channel has the best ROAS?',
  'Show me spend by advertiser',
  'Compare revenue across channels',
  'Where could budget move?',
]

function parseChartFromResponse(text: string): { clean: string; chart: any | null } {
  const chartMatch = text.match(/```chart\s*\n([\s\S]*?)\n```/)
  if (!chartMatch) return { clean: text, chart: null }

  const clean = text.replace(/```chart\s*\n[\s\S]*?\n```/, '').trim()

  try {
    const data = JSON.parse(chartMatch[1])
    const { title, type, labels, values, series_name } = data

    if (!labels || !values || labels.length < 2) return { clean, chart: null }

    const tooltip = {
      backgroundColor: 'rgba(20,23,29,0.95)',
      borderColor: 'rgba(255,255,255,0.08)',
      textStyle: { color: '#f3f4f6', fontSize: 12 },
    }

    if (type === 'pie') {
      return {
        clean,
        chart: {
          tooltip: { ...tooltip, trigger: 'item' },
          title: { text: title, left: 'center', textStyle: { color: '#f3f4f6', fontSize: 13, fontWeight: 600 } },
          series: [{
            type: 'pie',
            radius: ['35%', '65%'],
            top: 24,
            avoidLabelOverlap: true,
            itemStyle: { borderRadius: 4, borderColor: 'rgba(20,23,29,0.9)', borderWidth: 2 },
            label: { color: '#a1a8b4', fontSize: 11 },
            data: labels.map((name: string, i: number) => ({
              name,
              value: values[i],
              itemStyle: { color: SERIES_COLORS[i % SERIES_COLORS.length] },
            })),
          }],
        },
      }
    }

    if (type === 'line') {
      return {
        clean,
        chart: {
          tooltip: { ...tooltip, trigger: 'axis' },
          title: { text: title, left: 'center', textStyle: { color: '#f3f4f6', fontSize: 13, fontWeight: 600 } },
          grid: { left: 12, right: 16, top: 40, bottom: 0, containLabel: true },
          xAxis: { type: 'category', data: labels, axisLabel: { color: '#6f7885', fontSize: 10 }, axisLine: { lineStyle: { color: 'rgba(38,44,54,0.5)' } }, axisTick: { show: false } },
          yAxis: { type: 'value', axisLabel: { color: '#6f7885', fontSize: 10 }, splitLine: { lineStyle: { color: 'rgba(38,44,54,0.3)' } } },
          series: [{
            name: series_name || 'Value',
            type: 'line',
            data: values,
            smooth: true,
            symbol: 'circle',
            symbolSize: 6,
            lineStyle: { color: SERIES_COLORS[0], width: 2 },
            itemStyle: { color: SERIES_COLORS[0] },
            areaStyle: { color: { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: 'rgba(79,125,243,0.25)' }, { offset: 1, color: 'rgba(79,125,243,0)' }] } },
          }],
        },
      }
    }

    if (type === 'radar') {
      const max = Math.max(...values) * 1.2
      return {
        clean,
        chart: {
          tooltip: { ...tooltip },
          title: { text: title, left: 'center', textStyle: { color: '#f3f4f6', fontSize: 13, fontWeight: 600 } },
          radar: {
            indicator: labels.map((name: string) => ({ name, max })),
            shape: 'polygon',
            axisName: { color: '#a1a8b4', fontSize: 10 },
            splitLine: { lineStyle: { color: 'rgba(38,44,54,0.4)' } },
            splitArea: { show: false },
            axisLine: { lineStyle: { color: 'rgba(38,44,54,0.4)' } },
          },
          series: [{
            type: 'radar',
            data: [{ value: values, name: series_name || 'Value', areaStyle: { color: 'rgba(79,125,243,0.15)' }, lineStyle: { color: SERIES_COLORS[0] }, itemStyle: { color: SERIES_COLORS[0] } }],
          }],
        },
      }
    }

    // Default: bar chart
    return {
      clean,
      chart: {
        tooltip: { ...tooltip, trigger: 'axis' },
        title: { text: title, left: 'center', textStyle: { color: '#f3f4f6', fontSize: 13, fontWeight: 600 } },
        grid: { left: 12, right: 16, top: 40, bottom: 0, containLabel: true },
        xAxis: { type: 'category', data: labels, axisLabel: { color: '#6f7885', fontSize: 10, rotate: labels.length > 6 ? 30 : 0 }, axisLine: { lineStyle: { color: 'rgba(38,44,54,0.5)' } }, axisTick: { show: false } },
        yAxis: { type: 'value', axisLabel: { color: '#6f7885', fontSize: 10 }, splitLine: { lineStyle: { color: 'rgba(38,44,54,0.3)' } } },
        series: [{
          name: series_name || 'Value',
          type: 'bar',
          data: values.map((v: number, i: number) => ({ value: v, itemStyle: { color: SERIES_COLORS[i % SERIES_COLORS.length] } })),
          barWidth: '50%',
          itemStyle: { borderRadius: [4, 4, 0, 0] },
        }],
      },
    }
  } catch {
    return { clean, chart: null }
  }
}

async function send(text?: string) {
  const message = (text ?? draft.value).trim()
  if (!message || busy.value) return

  draft.value = ''
  error.value = ''
  messages.value.push({ role: 'user', text: message })
  busy.value = true
  controller = new AbortController()

  const groqMessages: GroqMessage[] = [
    { role: 'system', content: SYSTEM_PROMPT },
    ...messages.value
      .filter(m => m.text.length > 0)
      .slice(-12)
      .map(m => ({ role: m.role as 'user' | 'assistant', content: m.text })),
  ]

  try {
    let raw = await chatWithGroq(groqMessages, controller.signal)
    raw = raw.replace(/<think>[\s\S]*?<\/think>/g, '').trim()
    const { clean, chart } = parseChartFromResponse(raw)
    messages.value.push({ role: 'assistant', text: clean, html: renderMarkdown(clean), chart })
  } catch (caught) {
    if (caught instanceof DOMException && caught.name === 'AbortError') {
      messages.value.push({ role: 'assistant', text: 'Stopped.' })
    } else {
      error.value = caught instanceof Error ? caught.message : 'Something went wrong.'
    }
  } finally {
    busy.value = false
    controller = null
    await nextTick()
    document.getElementById('assistant-log')?.scrollTo({ top: 999999, behavior: 'smooth' })
  }
}

function stop() {
  controller?.abort()
}

function clear() {
  messages.value = []
  error.value = ''
}

watch(
  () => auth.user?.id,
  () => clear(),
)
</script>

<template>
  <div class="flex min-h-[calc(100dvh-8rem)] flex-col lg:min-h-0 lg:h-full">
    <!-- Header -->
    <div class="flex items-center gap-3 pb-4">
      <Sparkles :size="22" class="text-brand" />
      <div class="flex-1">
        <h2 class="text-title font-semibold">Ask Vantage</h2>
      </div>
      <button
        v-if="messages.length > 0"
        type="button"
        class="inline-flex items-center gap-1.5 rounded-[8px] px-3 py-1.5 text-micro text-ink-secondary hover:bg-page hover:text-ink"
        @click="clear"
      >
        <Trash2 :size="14" />
        Clear
      </button>
    </div>

    <!-- Messages -->
    <div id="assistant-log" class="flex-1 space-y-4 overflow-y-auto pb-4" aria-live="polite">
      <!-- Empty state -->
      <div v-if="messages.length === 0" class="space-y-6 py-8">
        <p class="text-sm text-ink-secondary">
          I'm your AI assistant powered by Groq. Ask me anything about your campaigns,
          spend, revenue, attribution, or budget optimization.
        </p>
        <div class="grid grid-cols-1 gap-2 sm:grid-cols-2">
          <button
            v-for="suggestion in suggestions"
            :key="suggestion"
            type="button"
            class="rounded-card border border-line/50 px-4 py-3 text-left text-sm text-ink-secondary transition-colors hover:border-brand/30 hover:text-ink"
            @click="send(suggestion)"
          >
            {{ suggestion }}
          </button>
        </div>
      </div>

      <!-- Chat messages -->
      <template v-for="(message, index) in messages" :key="index">
        <div
          class="max-w-[80%] rounded-card px-4 py-3 text-sm"
          :class="
            message.role === 'user'
              ? 'ml-auto bg-brand text-white'
              : 'mr-auto border border-line/50 bg-surface-raised/50 text-ink'
          "
        >
          <div v-if="message.html" class="assistant-prose" v-html="message.html" />
          <p v-else class="whitespace-pre-line">{{ message.text }}</p>
        </div>

        <!-- Generated chart -->
        <div
          v-if="message.chart"
          class="mr-auto max-w-[80%] rounded-card border border-line/50 bg-surface-raised/30 p-4"
        >
          <EChart :option="message.chart" :height="260" summary="Chart generated from AI response" />
        </div>
      </template>

      <LatticeLoader v-if="busy" status="working" label="Thinking" />
      <p v-if="error" role="alert" class="text-xs text-danger">{{ error }}</p>
    </div>

    <!-- Input -->
    <form class="border-t border-line/50 pt-4" @submit.prevent="send()">
      <div class="flex items-end gap-3 rounded-card border border-line/50 bg-surface-raised/30 p-3">
        <textarea
          id="assistant-input"
          v-model="draft"
          rows="2"
          maxlength="1000"
          class="flex-1 resize-none bg-transparent text-sm text-ink outline-none placeholder:text-ink-tertiary"
          placeholder="Ask about spend, ROAS, channels or budget…"
          @keydown.enter.exact.prevent="send()"
        />
        <div class="flex items-center gap-2">
          <span class="text-micro text-ink-tertiary">{{ draft.length }}/1000</span>
          <button
            v-if="busy"
            type="button"
            class="rounded-[6px] border border-line px-3 py-1.5 text-xs text-ink-secondary hover:text-ink"
            @click="stop"
          >
            Stop
          </button>
          <button
            type="submit"
            :disabled="busy || draft.trim().length === 0"
            class="inline-flex items-center gap-1.5 rounded-[8px] bg-brand px-4 py-2 text-xs font-medium text-white hover:bg-brand-hover disabled:opacity-40"
          >
            <Send :size="13" aria-hidden="true" />
            Send
          </button>
        </div>
      </div>
    </form>
  </div>
</template>

<style scoped>
.assistant-prose :deep(strong) {
  font-weight: 600;
  color: var(--color-ink);
}

.assistant-prose :deep(em) {
  font-style: italic;
  color: var(--color-ink-secondary);
}
</style>
