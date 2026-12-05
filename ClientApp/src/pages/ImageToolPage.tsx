import { useCallback, useEffect, useState } from 'react'
import { useAuth } from '../auth/AuthContext'
import { ImageHistory, type HistoryStatus } from '../components/ImageHistory'
import { ImageToolForm } from '../components/ImageToolForm'
import { ProcessingResult } from '../components/ProcessingResult'
import { useI18n } from '../i18n/I18nContext'
import { useImageUpdates } from '../realtime/useImageUpdates'
import {
  ApiError,
  ImageService,
  isInProgress,
  type ImageOperation,
  type ImageStatus,
  type ProcessedImage,
} from '../services/api'
import { isUnauthorized } from '../utils/errors'

/** Fallback in case a SignalR event is missed (hub not connected yet, network blip, ...). */
export const POLL_INTERVAL_MS = 5000

interface LastResult {
  id: number
  originalFile: File
}

const STATUS_ORDER: Record<ImageStatus, number> = { Pending: 0, Processing: 1, Completed: 2, Failed: 2 }

/** Inserts or replaces an image, never moving it back to an earlier status (events and responses may race). */
function upsertImage(list: ProcessedImage[], image: ProcessedImage): ProcessedImage[] {
  const existing = list.find((item) => item.id === image.id)
  if (!existing) return [image, ...list]
  if (STATUS_ORDER[existing.status] > STATUS_ORDER[image.status]) return list
  return list.map((item) => (item.id === image.id ? image : item))
}

interface ImageToolPageProps {
  operation: ImageOperation
}

/** Upload form, latest result and history of one operation (compression or conversion). */
export function ImageToolPage({ operation }: ImageToolPageProps) {
  const { t } = useI18n()
  const { handleUnauthorized } = useAuth()
  const [history, setHistory] = useState<ProcessedImage[]>([])
  const [historyStatus, setHistoryStatus] = useState<HistoryStatus>('loading')
  const [lastResult, setLastResult] = useState<LastResult | null>(null)
  const [deleteError, setDeleteError] = useState<string | null>(null)

  // State is only updated after the request settles (initial status is already 'loading').
  const fetchHistory = useCallback(async () => {
    try {
      setHistory(await ImageService.list(operation))
      setHistoryStatus('ready')
    } catch (err) {
      if (isUnauthorized(err)) {
        handleUnauthorized()
        return
      }
      setHistoryStatus('error')
    }
  }, [operation, handleUnauthorized])

  useEffect(() => {
    // False positive: fetchHistory only sets state after the request resolves.
    // oxlint-disable-next-line react/set-state-in-effect
    fetchHistory()
  }, [fetchHistory])

  const applyUpdate = useCallback(
    (image: ProcessedImage) => {
      // The hub sends updates of every operation; the other page shows the rest.
      if (image.operation !== operation) return
      setHistory((prev) => upsertImage(prev, image))
    },
    [operation],
  )

  useImageUpdates({ onImageUpdated: applyUpdate, onReconnected: fetchHistory })

  // Poll images that are still in progress, so the page never gets stuck on a missed event.
  const pendingIds = history.filter(isInProgress).map((image) => image.id).join(',')
  useEffect(() => {
    if (!pendingIds) return
    const ids = pendingIds.split(',').map(Number)
    const timer = setInterval(async () => {
      for (const id of ids) {
        try {
          applyUpdate(await ImageService.get(id))
        } catch (err) {
          if (isUnauthorized(err)) {
            handleUnauthorized()
            return
          }
          if (err instanceof ApiError && err.status === 404) {
            setHistory((prev) => prev.filter((image) => image.id !== id))
          }
        }
      }
    }, POLL_INTERVAL_MS)
    return () => clearInterval(timer)
  }, [pendingIds, applyUpdate, handleUnauthorized])

  const retryHistory = () => {
    setHistoryStatus('loading')
    fetchHistory()
  }

  const handleUploaded = (image: ProcessedImage, originalFile: File) => {
    setLastResult({ id: image.id, originalFile })
    applyUpdate(image)
  }

  const removeFromState = (id: number) => {
    setHistory((prev) => prev.filter((image) => image.id !== id))
    setLastResult((prev) => (prev?.id === id ? null : prev))
  }

  const handleDelete = async (image: ProcessedImage) => {
    const name = image.originalFileName || t('history.untitled')
    if (!window.confirm(t('history.deleteConfirm', { name }))) return

    setDeleteError(null)
    try {
      await ImageService.remove(image.id)
      removeFromState(image.id)
    } catch (err) {
      if (isUnauthorized(err)) {
        handleUnauthorized()
        return
      }
      if (err instanceof ApiError && err.status === 404) {
        removeFromState(image.id)
        return
      }
      setDeleteError(t('history.deleteError'))
    }
  }

  const resultImage = lastResult ? history.find((image) => image.id === lastResult.id) : undefined

  return (
    <div className="upload-page">
      <div className="upload-grid">
        <ImageToolForm operation={operation} onUploaded={handleUploaded} />
        {lastResult && resultImage && <ProcessingResult image={resultImage} originalFile={lastResult.originalFile} />}
      </div>
      <ImageHistory
        operation={operation}
        images={history}
        status={historyStatus}
        onRetry={retryHistory}
        onDelete={handleDelete}
        deleteError={deleteError}
      />
    </div>
  )
}
