#!/usr/bin/env node
/**
 * Generates deterministic demo seed data, gzip-compresses it, and writes
 * web/src/data/seed-bundle.ts with the base64-encoded payload.
 *
 * Run:  node web/scripts/generate-seed-bundle.mjs
 */

import { gzipSync } from 'node:zlib'
import { writeFileSync, mkdirSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const __dirname = dirname(fileURLToPath(import.meta.url))
const OUT = resolve(__dirname, '..', 'src', 'data', 'seed-bundle.ts')

// ── Deterministic PRNG (mulberry32) ─────────────────────────────────────────
function mulberry32(seed) {
  let s = seed | 0
  return () => {
    s = (s + 0x6d2b79f5) | 0
    let t = Math.imul(s ^ (s >>> 15), 1 | s)
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296
  }
}
const rng = mulberry32(20261202)
function rand(min, max) { return min + rng() * (max - min) }
function randInt(min, max) { return Math.floor(rand(min, max + 1)) }
function pick(arr) { return arr[Math.floor(rng() * arr.length)] }
function round2(n) { return Math.round(n * 100) / 100 }

// ── Constants ───────────────────────────────────────────────────────────────
const TODAY = '2026-12-02'
const TODAY_DT = new Date(`${TODAY}T00:00:00Z`)

function daysAgo(n) {
  const d = new Date(TODAY_DT)
  d.setUTCDate(d.getUTCDate() - n)
  return d.toISOString().slice(0, 10)
}
function isoNow(minutesAgo = 0) {
  const d = new Date(TODAY_DT)
  d.setUTCHours(12, 0, 0, 0)
  d.setUTCMinutes(d.getUTCMinutes() - minutesAgo)
  return d.toISOString()
}

const ADVERTISER_IDS = [
  'a1000000-0000-0000-0000-000000000001',
  'a2000000-0000-0000-0000-000000000002',
  'a3000000-0000-0000-0000-000000000003',
]
const ADVERTISER_NAMES = ['Aster Mobile', 'Bloom Retail', 'Cobalt Finance']

const CAMPAIGN_SUFFIXES = [
  'Always-On Search',
  'Festive Social Push',
  'Display Retargeting',
  'Video Awareness',
  'Monsoon Sale',
]
const CHANNELS = ['Search', 'Social', 'Display', 'Video', 'Search']
const STATUSES = ['Active', 'Active', 'Paused', 'Draft', 'Completed']

function campaignId(advIdx, campIdx) {
  const a = advIdx + 1
  const c = campIdx + 1
  return `c${a}00000${c}-0000-0000-0000-00000000000${c}`
}
function conversionId(advIdx, idx) {
  const a = advIdx + 1
  const i = String(idx + 1).padStart(4, '0')
  return `d${a}${i}00-0000-0000-0000-000000000000`
}

// ── Advertisers ─────────────────────────────────────────────────────────────
const advertisers = ADVERTISER_IDS.map((id, i) => ({
  id,
  name: ADVERTISER_NAMES[i],
  isActive: true,
  createdAt: new Date(Date.UTC(2026, 7, 20 + i)).toISOString(),
  campaignCount: 5,
}))

// ── Campaigns (per advertiser) ──────────────────────────────────────────────
function buildCampaigns(advIdx) {
  const advName = ADVERTISER_NAMES[advIdx]
  const advId = ADVERTISER_IDS[advIdx]
  return CAMPAIGN_SUFFIXES.map((suffix, i) => {
    const budget = round2(360000 + i * 135000 + randInt(0, 20) * 1000)
    const spentFraction = STATUSES[i] === 'Completed' ? rand(0.85, 0.98)
      : STATUSES[i] === 'Active' ? rand(0.35, 0.72)
      : STATUSES[i] === 'Paused' ? rand(0.2, 0.45)
      : 0
    const spent = round2(budget * spentFraction)
    const revenue = round2(spent * rand(1.2, 3.8))
    const conversions = Math.round(revenue / rand(800, 2500))
    const roas = spent > 0 ? round2(revenue / spent) : null
    const budgetUsedPercent = round2((spent / budget) * 100)
    return {
      id: campaignId(advIdx, i),
      advertiserId: advId,
      advertiserName: advName,
      name: `${advName} – ${suffix}`,
      channel: CHANNELS[i],
      status: STATUSES[i],
      budget,
      spent,
      revenue,
      conversions,
      roas,
      budgetUsedPercent,
    }
  })
}

// ── Dashboard ───────────────────────────────────────────────────────────────
function buildDashboard() {
  const from = daysAgo(89)
  const to = TODAY

  // Totals
  const totalSpend = round2(rand(2500000, 4000000))
  const totalRevenue = round2(rand(5000000, 8000000))
  const totalImpressions = randInt(150000, 300000)
  const totalClicks = randInt(8000, 15000)
  const totalConversions = randInt(400, 800)
  const ctr = round2((totalClicks / totalImpressions) * 100)
  const cpc = round2(totalSpend / totalClicks)
  const cpa = round2(totalSpend / totalConversions)
  const roas = round2(totalRevenue / totalSpend)
  const roi = round2(((totalRevenue - totalSpend) / totalSpend) * 100)

  const current = {
    spend: totalSpend, revenue: totalRevenue, impressions: totalImpressions,
    clicks: totalClicks, ctr, cpc, conversions: totalConversions, cpa, roas, roi,
  }

  // Previous period (slightly worse)
  const prevSpend = round2(totalSpend * rand(0.85, 0.98))
  const prevRevenue = round2(totalRevenue * rand(0.78, 0.95))
  const prevImpressions = randInt(Math.round(totalImpressions * 0.8), totalImpressions)
  const prevClicks = randInt(Math.round(totalClicks * 0.82), totalClicks)
  const prevConversions = randInt(Math.round(totalConversions * 0.75), totalConversions)
  const previous = {
    spend: prevSpend, revenue: prevRevenue, impressions: prevImpressions,
    clicks: prevClicks, ctr: round2((prevClicks / prevImpressions) * 100),
    cpc: round2(prevSpend / prevClicks), conversions: prevConversions,
    cpa: round2(prevSpend / prevConversions),
    roas: round2(prevRevenue / prevSpend),
    roi: round2(((prevRevenue - prevSpend) / prevSpend) * 100),
  }

  const change = {}
  for (const key of Object.keys(current)) {
    const c = current[key]
    const p = previous[key]
    change[key] = p !== 0 && p != null ? round2(((c - p) / Math.abs(p)) * 100) : null
  }

  // Trend: 30 daily points
  const trend = []
  for (let d = 29; d >= 0; d--) {
    const dayDate = daysAgo(d)
    const weekend = new Date(`${dayDate}T00:00:00Z`).getUTCDay() % 6 === 0
    const factor = weekend ? 0.7 : 1
    trend.push({
      date: dayDate,
      spend: round2((totalSpend / 90) * factor * rand(0.75, 1.3)),
      revenue: round2((totalRevenue / 90) * factor * rand(0.7, 1.35)),
      impressions: Math.round((totalImpressions / 90) * factor * rand(0.7, 1.3)),
      clicks: Math.round((totalClicks / 90) * factor * rand(0.65, 1.35)),
      conversions: Math.round((totalConversions / 90) * factor * rand(0.5, 1.5)),
    })
  }

  // Channels
  const channelNames = ['Search', 'Social', 'Display', 'Video']
  const channelShares = [0.42, 0.28, 0.18, 0.12]
  const channels = channelNames.map((name, i) => {
    const share = channelShares[i]
    const spend = round2(totalSpend * share * rand(0.9, 1.1))
    const revenue = round2(totalRevenue * share * rand(0.85, 1.15))
    const impressions = Math.round(totalImpressions * share * rand(0.85, 1.15))
    const clicks = Math.round(totalClicks * share * rand(0.85, 1.15))
    const conversions = Math.round(totalConversions * share * rand(0.8, 1.2))
    return {
      channel: name, spend, revenue, impressions, clicks, conversions,
      ctr: round2((clicks / impressions) * 100),
      roas: round2(revenue / spend),
    }
  })

  // Top campaigns (first advertiser's 5 campaigns)
  const topCampaigns = buildCampaigns(0).map(c => ({
    id: c.id, name: c.name, channel: c.channel, status: c.status,
    budget: c.budget, spent: c.spent, revenue: c.revenue,
    conversions: c.conversions, roas: c.roas, budgetUsedPercent: c.budgetUsedPercent,
  }))

  // Spend buckets
  const spendBuckets = [
    { label: '₹0 – ₹100K', min: 0, max: 100000, campaignCount: randInt(2, 5), totalSpend: round2(rand(80000, 250000)) },
    { label: '₹100K – ₹250K', min: 100000, max: 250000, campaignCount: randInt(3, 7), totalSpend: round2(rand(400000, 1100000)) },
    { label: '₹250K – ₹500K', min: 250000, max: 500000, campaignCount: randInt(2, 5), totalSpend: round2(rand(600000, 1800000)) },
    { label: '₹500K+', min: 500000, max: 999999999, campaignCount: randInt(1, 3), totalSpend: round2(rand(500000, 1200000)) },
  ]

  return {
    from, to,
    advertiserName: null,
    channel: null,
    model: 'last-touch',
    timeZone: 'UTC',
    totals: { current, previous, change },
    trend,
    channels,
    topCampaigns,
    spendBuckets,
    attribution: {
      model: 'last-touch',
      calculatedAt: isoNow(23),
      stale: false,
    },
  }
}

// ── Attribution results (per advertiser) ────────────────────────────────────
function buildAttributionResults(advIdx) {
  const advertiserId = ADVERTISER_IDS[advIdx]
  const from = daysAgo(89)
  const to = TODAY
  const totalConversions = randInt(120, 280)
  const models = ['first-touch', 'last-touch', 'linear'].map(model => {
    const attributed = Math.round(totalConversions * rand(0.72, 0.88))
    const revenue = round2(rand(1200000, 3200000))
    const unattributed = totalConversions - attributed
    const unattributedRevenue = round2(revenue * (unattributed / totalConversions) * rand(0.8, 1.2))
    return { model, conversions: attributed, revenue, unattributedConversions: unattributed, unattributedRevenue }
  })

  return {
    advertiserId, from, to, models,
    lastRunAt: isoNow(23),
    stale: false,
    runsRunning: 0,
  }
}

// ── Attribution conversions (per advertiser) ────────────────────────────────
function buildConversions(advIdx) {
  const campaigns = buildCampaigns(advIdx)
  const result = []
  for (let i = 0; i < 20; i++) {
    const dAgo = randInt(0, 60)
    const dt = new Date(TODAY_DT)
    dt.setUTCDate(dt.getUTCDate() - dAgo)
    dt.setUTCHours(randInt(8, 20), randInt(0, 59), randInt(0, 59))
    const attributed = rng() < 0.82
    result.push({
      conversionId: conversionId(advIdx, i),
      occurredAt: dt.toISOString(),
      revenue: round2(rand(400, 4800)),
      attributed,
      campaignName: attributed ? pick(campaigns).name : null,
    })
  }
  result.sort((a, b) => b.occurredAt.localeCompare(a.occurredAt))
  return result
}

// ── Budget suggestions (per advertiser) ─────────────────────────────────────
function buildBudgetSuggestion(advIdx) {
  const campaigns = buildCampaigns(advIdx)
  const inputs = campaigns
    .filter(c => c.status !== 'Draft')
    .map(c => {
      const clicks = randInt(300, 3000)
      return {
        campaignId: c.id,
        name: c.name,
        spend: c.spent,
        clicks,
        revenue: c.revenue,
        roas: c.roas,
      }
    })

  const sorted = [...inputs].filter(i => i.roas != null).sort((a, b) => a.roas - b.roas)
  const lowest = sorted[0]
  const highest = sorted[sorted.length - 1]
  const moveAmount = round2(Math.min(lowest.spend * 0.15, 50000))

  return {
    hasSuggestion: true,
    reason: `${lowest.name} has the lowest ROAS (${lowest.roas}×). Moving ₹${(moveAmount / 1000).toFixed(0)}K to ${highest.name} (${highest.roas}× ROAS) could improve overall returns.`,
    fromCampaignId: lowest.campaignId,
    fromCampaignName: lowest.name,
    toCampaignId: highest.campaignId,
    toCampaignName: highest.name,
    moveAmount,
    lowestRoas: lowest.roas,
    highestRoas: highest.roas,
    inputs,
  }
}

// ── Assemble seed ───────────────────────────────────────────────────────────
const seed = {
  '/advertisers': advertisers,
  '/dashboard': buildDashboard(),
  '/attribution/results': Object.fromEntries(
    ADVERTISER_IDS.map((id, i) => [id, buildAttributionResults(i)]),
  ),
  '/attribution/conversions': Object.fromEntries(
    ADVERTISER_IDS.map((id, i) => [id, buildConversions(i)]),
  ),
  '/budget-suggestions': Object.fromEntries(
    ADVERTISER_IDS.map((id, i) => [id, buildBudgetSuggestion(i)]),
  ),
}

// ── Compress and write ──────────────────────────────────────────────────────
const json = JSON.stringify(seed)
const compressed = gzipSync(Buffer.from(json, 'utf-8'), { level: 9 })
const b64 = compressed.toString('base64')

mkdirSync(dirname(OUT), { recursive: true })
writeFileSync(
  OUT,
  `// Auto-generated by scripts/generate-seed-bundle.mjs — do not edit\nexport const SEED_COMPRESSED = '${b64}'\n`,
)

const ratio = ((1 - compressed.length / json.length) * 100).toFixed(1)
console.log(
  `Seed bundle written to ${OUT}\n` +
  `  JSON: ${(json.length / 1024).toFixed(1)} KB\n` +
  `  Gzip: ${(compressed.length / 1024).toFixed(1)} KB\n` +
  `  Base64: ${(b64.length / 1024).toFixed(1)} KB\n` +
  `  Compression: ${ratio}%`,
)
