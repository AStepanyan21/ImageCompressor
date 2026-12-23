import { useCallback, useEffect, useState } from 'react'
import { useAuth } from './auth/AuthContext'
import { ApiError, isInProgress, type ProcessingStatus } from './services/api'
import { isUnauthorized } from './utils/errors'

/** Fallback in case a SignalR event is missed (hub not connected yet, network blip, ...). */
export const POLL_INTERVAL_MS = 5000

export type HistoryStatus = 'loading' | 'ready' | 'error'

interface HistoryItem {
  id: number
  status: ProcessingStatus
}

interface HistoryService<T> {
  get: (id: number) => Promise<T>
  remove: (id: number) => Promise<void>
}

const STATUS_ORDER: Record<ProcessingStatus, number> = { Pending: 0, Processing: 1, Completed: 2, Failed: 2 }

/** Inserts or replaces an item, never moving it back to an earlier status (events and responses may race). */
function upsert<T extends HistoryItem>(list: T[], item: T): T[] {
  const existing = list.find((other) => other.id === item.id)
  if (!existing) return [item, ...list]
  if (STATUS_ORDER[existing.status] > STATUS_ORDER[item.status]) return list
  return list.map((other) => (other.id === item.id ? item : other))
}

/**
 * History of images or videos: loads it, polls the items that are still in progress and deletes items.
 * `load` must be stable (a module function or `useCallback`).
 */
export function useProcessingHistory<T extends HistoryItem>(load: () => Promise<T[]>, service: HistoryService<T>) {
  const { handleUnauthorized } = useAuth()
  const [items, setItems] = useState<T[]>([])
  const [status, setStatus] = useState<HistoryStatus>('loading')
  const [deleteFailed, setDeleteFailed] = useState(false)

  // State is only updated after the request settles (initial status is already 'loading').
  const refresh = useCallback(async () => {
    try {
      setItems(await load())
      setStatus('ready')
    } catch (err) {
      if (isUnauthorized(err)) {
        handleUnauthorized()
        return
      }
      setStatus('error')
    }
  }, [load, handleUnauthorized])

  useEffect(() => {
    // False positive: refresh only sets state after the request resolves.
    // oxlint-disable-next-line react/set-state-in-effect
    refresh()
  }, [refresh])

  const applyUpdate = useCallback((item: T) => setItems((prev) => upsert(prev, item)), [])
  const removeFromState = (id: number) => setItems((prev) => prev.filter((item) => item.id !== id))

  // Poll items that are still in progress, so the page never gets stuck on a missed event.
  const pendingIds = items.filter(isInProgress).map((item) => item.id).join(',')
  useEffect(() => {
    if (!pendingIds) return
    const ids = pendingIds.split(',').map(Number)
    const timer = setInterval(async () => {
      for (const id of ids) {
        try {
          applyUpdate(await service.get(id))
        } catch (err) {
          if (isUnauthorized(err)) {
            handleUnauthorized()
            return
          }
          if (err instanceof ApiError && err.status === 404) removeFromState(id)
        }
      }
    }, POLL_INTERVAL_MS)
    return () => clearInterval(timer)
  }, [pendingIds, applyUpdate, service, handleUnauthorized])

  const retry = () => {
    setStatus('loading')
    refresh()
  }

  const remove = async (id: number) => {
    setDeleteFailed(false)
    try {
      await service.remove(id)
      removeFromState(id)
    } catch (err) {
      if (isUnauthorized(err)) {
        handleUnauthorized()
      } else if (err instanceof ApiError && err.status === 404) {
        removeFromState(id)
      } else {
        setDeleteFailed(true)
      }
    }
  }

  return { items, status, deleteFailed, refresh, retry, applyUpdate, remove }
}
