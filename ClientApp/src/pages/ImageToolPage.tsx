import { useCallback, useState } from 'react'
import { ImageHistory } from '../components/ImageHistory'
import { ImageToolForm } from '../components/ImageToolForm'
import { ProcessingResult } from '../components/ProcessingResult'
import { useI18n } from '../i18n/I18nContext'
import { useImageUpdates } from '../realtime/useImageUpdates'
import { ImageService, type ImageOperation, type ProcessedImage } from '../services/api'
import { useProcessingHistory } from '../useProcessingHistory'

interface LastResult {
  id: number
  originalFile: File
}

interface ImageToolPageProps {
  operation: ImageOperation
}

/** Upload form, latest result and history of one operation (compression or conversion). */
export function ImageToolPage({ operation }: ImageToolPageProps) {
  const { t } = useI18n()
  const load = useCallback(() => ImageService.list(operation), [operation])
  const history = useProcessingHistory<ProcessedImage>(load, ImageService)
  const [lastResult, setLastResult] = useState<LastResult | null>(null)

  useImageUpdates({
    onImageUpdated: (image) => {
      // The hub sends updates of every operation; the other page shows the rest.
      if (image.operation === operation) history.applyUpdate(image)
    },
    onReconnected: history.refresh,
  })

  const handleUploaded = (image: ProcessedImage, originalFile: File) => {
    setLastResult({ id: image.id, originalFile })
    history.applyUpdate(image)
  }

  const handleDelete = (image: ProcessedImage) => {
    const name = image.originalFileName || t('history.untitled')
    if (window.confirm(t('history.deleteConfirm', { name }))) history.remove(image.id)
  }

  const resultImage = lastResult ? history.items.find((image) => image.id === lastResult.id) : undefined

  return (
    <div className="upload-page">
      <div className="upload-grid">
        <ImageToolForm operation={operation} onUploaded={handleUploaded} />
        {lastResult && resultImage && <ProcessingResult image={resultImage} originalFile={lastResult.originalFile} />}
      </div>
      <ImageHistory
        operation={operation}
        images={history.items}
        status={history.status}
        onRetry={history.retry}
        onDelete={handleDelete}
        deleteError={history.deleteFailed ? t('history.deleteError') : null}
      />
    </div>
  )
}
