const CACHE_PREFIX = 'vantage_cache_'

type SeedBundle = Record<string, unknown>

let seedMap: SeedBundle | null = null
let primePromise: Promise<void> | null = null

async function decompress(base64: string): Promise<SeedBundle> {
  const binary = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0))
  if (typeof DecompressionStream === 'undefined') return {}
  const ds = new DecompressionStream('gzip')
  const writer = ds.writable.getWriter()
  writer.write(binary)
  writer.close()
  return JSON.parse(await new Response(ds.readable).text())
}

function writeCacheEntry(path: string, data: unknown): void {
  try {
    localStorage.setItem(`${CACHE_PREFIX}${path}`, JSON.stringify({ data, ts: Date.now() }))
  } catch {
    // quota exceeded — seed priming is best-effort
  }
}

function buildCachePaths(entries: SeedBundle): [string, unknown][] {
  const today = new Date().toISOString().slice(0, 10)
  const from30 = new Date(Date.now() - 29 * 86_400_000).toISOString().slice(0, 10)
  const from90 = new Date(Date.now() - 89 * 86_400_000).toISOString().slice(0, 10)

  const pairs: [string, unknown][] = []
  const advertisers = entries['/advertisers'] as { id: string }[] | undefined
  const defaultId = advertisers?.[0]?.id

  if (advertisers) {
    pairs.push(['/advertisers', advertisers])
  }

  if (entries['/dashboard']) {
    pairs.push([`/dashboard?from=${from30}&to=${today}&model=last-touch`, entries['/dashboard']])
  }

  if (defaultId) {
    const results = entries['/attribution/results'] as Record<string, unknown> | undefined
    if (results?.[defaultId]) {
      pairs.push([
        `/attribution/results?advertiserId=${defaultId}&from=${from90}&to=${today}`,
        results[defaultId],
      ])
    }

    const conversions = entries['/attribution/conversions'] as Record<string, unknown> | undefined
    if (conversions?.[defaultId]) {
      pairs.push([
        `/attribution/conversions?advertiserId=${defaultId}&from=${from90}&to=${today}&model=last-touch`,
        conversions[defaultId],
      ])
    }

    const suggestions = entries['/budget-suggestions'] as Record<string, unknown> | undefined
    if (suggestions?.[defaultId]) {
      pairs.push([
        `/budget-suggestions?advertiserId=${defaultId}&model=last-touch`,
        suggestions[defaultId],
      ])
    }
  }

  return pairs
}

export function primeSeedCache(): Promise<void> {
  if (primePromise) return primePromise

  primePromise = (async () => {
    try {
      const { SEED_COMPRESSED } = await import('@/data/seed-bundle')
      seedMap = await decompress(SEED_COMPRESSED)
      for (const [path, data] of buildCachePaths(seedMap)) {
        if (!localStorage.getItem(`${CACHE_PREFIX}${path}`)) {
          writeCacheEntry(path, data)
        }
      }
    } catch {
      // Seed data is best-effort; real API calls are the source of truth
    }
  })()

  return primePromise
}
