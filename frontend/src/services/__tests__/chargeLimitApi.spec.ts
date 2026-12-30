import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { chargeLimitApi } from '@/services/chargeLimitApi'
import { makeResponse, type FetchSpy } from './fetchStub'

describe('chargeLimitApi', () => {
  beforeEach(() => {
    vi.resetAllMocks()
  })

  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('reads the saved limit for the car', async () => {
    const fetchSpy = vi
      .fn<FetchSpy>()
      .mockResolvedValue(makeResponse(200, { targetSocPercent: 80, autoStop: true }))
    vi.stubGlobal('fetch', fetchSpy)

    expect(await chargeLimitApi.get('VIN1')).toEqual({ targetSocPercent: 80, autoStop: true })
    expect(fetchSpy.mock.calls[0]![0]).toBe('/api/vehicles/VIN1/charge-limit')
  })

  it('saves the toggled limit on the server', async () => {
    const fetchSpy = vi
      .fn<FetchSpy>()
      .mockResolvedValue(makeResponse(200, { targetSocPercent: 80, autoStop: true }))
    vi.stubGlobal('fetch', fetchSpy)

    await chargeLimitApi.save('VIN1', { targetSocPercent: 80, autoStop: true })

    const [url, options] = fetchSpy.mock.calls[0]!
    expect(url).toBe('/api/vehicles/VIN1/charge-limit')
    expect(options!.method).toBe('PUT')
    expect(JSON.parse(options!.body as string)).toEqual({ targetSocPercent: 80, autoStop: true })
  })
})
