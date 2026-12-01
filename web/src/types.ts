export type Role = 'AgencyAdmin' | 'CampaignManager' | 'AdvertiserViewer'

export interface UserSummary {
  id: string
  email: string
  role: Role
  tenantId: string
  tenantName: string
  advertiserId: string | null
  advertiserName: string | null
}

export interface LoginResponse {
  accessToken: string
  expiresIn: number
  user: UserSummary
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}

export interface UserRow {
  id: string
  email: string
  role: Role
  isActive: boolean
  advertiserId: string | null
  advertiserName: string | null
  createdAt: string
}

export interface ApiKeyRow {
  id: string
  prefix: string
  createdAt: string
  revokedAt: string | null
  isActive: boolean
}

export interface CreatedApiKey {
  id: string
  prefix: string
  key: string
  createdAt: string
}

export interface Advertiser {
  id: string
  name: string
  isActive: boolean
  createdAt: string
  campaignCount: number
}

export interface Campaign {
  id: string
  advertiserId: string
  advertiserName: string
  name: string
  channel: string
  status: string
  startDate: string
  endDate: string
  budget: number
  spent: number
  remaining: number
  budgetUsedPercent: number
  rowVersion: string
  createdAt: string
  allowedStatuses: string[]
}

export interface SpendEntry {
  id: string
  amount: number
  occurredAt: string
  idempotencyKey: string
}

export interface DeliveryPoint {
  date: string
  impressions: number
  clicks: number
}

export interface CampaignDetail {
  campaign: Campaign
  spend: SpendEntry[]
  delivery: DeliveryPoint[]
  spendEntryCount: number
}

export interface SpendResult {
  entryId: string
  amount: number
  spent: number
  budget: number
  occurredAt: string
  replayed: boolean
}

export interface MetricSet {
  spend: number
  revenue: number
  impressions: number
  clicks: number
  ctr: number | null
  cpc: number | null
  conversions: number
  cpa: number | null
  roas: number | null
  roi: number | null
}

export interface TrendPoint {
  date: string
  spend: number
  revenue: number
  impressions: number
  clicks: number
  conversions: number
}

export interface ChannelRow {
  channel: string
  spend: number
  revenue: number
  impressions: number
  clicks: number
  conversions: number
  ctr: number | null
  roas: number | null
}

export interface CampaignRow {
  id: string
  name: string
  channel: string
  status: string
  budget: number
  spent: number
  revenue: number
  conversions: number
  roas: number | null
  budgetUsedPercent: number
}

export interface SpendBucket {
  label: string
  min: number
  max: number
  campaignCount: number
  totalSpend: number
}

export interface Dashboard {
  from: string
  to: string
  advertiserName: string | null
  channel: string | null
  model: string
  timeZone: string
  totals: {
    current: MetricSet
    previous: MetricSet
    change: Record<string, number | null>
  }
  trend: TrendPoint[]
  channels: ChannelRow[]
  topCampaigns: CampaignRow[]
  spendBuckets: SpendBucket[]
  attribution: { model: string; calculatedAt: string | null; stale: boolean }
}

export interface CampaignPerformance {
  campaign: CampaignRow
  metrics: MetricSet
  trend: TrendPoint[]
  from: string
  to: string
  model: string
}

export interface ModelSummary {
  model: string
  conversions: number
  revenue: number
  unattributedConversions: number
  unattributedRevenue: number
}

export interface AttributionResult {
  advertiserId: string
  from: string
  to: string
  models: ModelSummary[]
  lastRunAt: string | null
  stale: boolean
  runsRunning: number
}

export interface AttributionRun {
  id: string
  advertiserId: string
  from: string
  to: string
  status: string
  startedAt: string
  completedAt: string | null
  conversionCount: number
  error: string | null
}

export interface ConversionListItem {
  conversionId: string
  occurredAt: string
  revenue: number
  attributed: boolean
  campaignName: string | null
}

export interface Journey {
  conversionId: string
  conversionAt: string
  revenue: number
  model: string
  touches: {
    eventId: string
    campaignId: string
    campaignName: string
    occurredAt: string
    revenue: number | null
    fraction: number | null
  }[]
}

export interface BudgetSuggestion {
  hasSuggestion: boolean
  reason: string | null
  fromCampaignId: string | null
  fromCampaignName: string | null
  toCampaignId: string | null
  toCampaignName: string | null
  moveAmount: number | null
  lowestRoas: number | null
  highestRoas: number | null
  inputs: {
    campaignId: string
    name: string
    spend: number
    clicks: number
    revenue: number
    roas: number | null
  }[]
}

export interface FailedEvent {
  id: string
  eventId: string
  reason: string
  attempts: number
  status: string
  createdAt: string
  payload: string
}

export interface AuditRow {
  id: number
  at: string
  actorId: string | null
  actorEmail: string | null
  action: string
  entity: string
  entityId: string
  changes: string
}

export interface AssistantCardRow {
  label: string
  value: string
  detail: string | null
}

export interface AssistantCard {
  type: string
  title: string
  subtitle: string | null
  rows: AssistantCardRow[]
}

export interface AssistantReply {
  answer: string
  cards: AssistantCard[]
  assumptions: string[]
  mode: string
  correlationId: string
  suggestions: string[]
  clarification: string | null
}
