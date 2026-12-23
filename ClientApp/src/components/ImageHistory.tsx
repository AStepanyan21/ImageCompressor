import { useState } from 'react'
import { useI18n } from '../i18n/I18nContext'
import type { TranslationKey } from '../i18n/translations'
import { isInProgress, type ImageOperation, type ProcessedImage } from '../services/api'
import type { HistoryStatus } from '../useProcessingHistory'
import { canPreview, formatBytes, formatDate, formatLabel, formatPercent, savingsRatio } from '../utils/format'
import { ImageViewer } from './ImageViewer'

interface ImageHistoryProps {
  operation: ImageOperation
  images: ProcessedImage[]
  status: HistoryStatus
  onRetry: () => void
  onDelete?: (image: ProcessedImage) => void
  /** Error from the last delete attempt. */
  deleteError?: string | null
}

export function ImageHistory({ operation, images, status, onRetry, onDelete, deleteError }: ImageHistoryProps) {
  const { t, language } = useI18n()
  const isConvert = operation === 'Convert'
  // Track by id, not index: a new upload is prepended and would shift indexes.
  const [viewedId, setViewedId] = useState<number | null>(null)
  // Only finished images the browser can display can be opened in the viewer.
  const viewable = images.filter((image) => image.url && canPreview(image.resultContentType))
  const viewedIndex = viewedId === null ? -1 : viewable.findIndex((image) => image.id === viewedId)

  return (
    <section className="card history-card" aria-labelledby="history-title">
      <h2 id="history-title">{t(isConvert ? 'convert.historyTitle' : 'history.title')}</h2>

      {status === 'loading' && (
        <p className="muted" role="status">
          <span className="spinner spinner-small" aria-hidden="true" /> {t('common.loading')}
        </p>
      )}

      {status === 'error' && (
        <div className="error-message" role="alert">
          {t('history.loadError')}{' '}
          <button type="button" className="btn-link" onClick={onRetry}>
            {t('history.retry')}
          </button>
        </div>
      )}

      {deleteError && (
        <div className="error-message" role="alert">
          {deleteError}
        </div>
      )}

      {status === 'ready' && images.length === 0 && <p className="muted">{t(isConvert ? 'convert.historyEmpty' : 'history.empty')}</p>}

      {images.length > 0 && (
        <ul className="history-list">
          {images.map((image) => {
            const name = image.originalFileName || t('history.untitled')
            const completed = image.status === 'Completed' && image.url
            // E.g. TIFF: still downloadable, but shown as a format badge instead of a broken thumbnail.
            const openable = completed && canPreview(image.resultContentType)
            return (
              <li key={image.id} className="history-item">
                {openable ? (
                  <button
                    type="button"
                    className="history-open"
                    onClick={() => setViewedId(image.id)}
                    aria-label={t('history.open', { name })}
                  >
                    <img src={image.url ?? undefined} alt="" className="history-thumb" loading="lazy" />
                  </button>
                ) : (
                  <div
                    className={`history-thumb history-thumb-placeholder${completed ? ' history-thumb-format' : ''}`}
                    aria-hidden="true"
                  >
                    {completed ? formatLabel(image.resultContentType) : isInProgress(image) ? <span className="spinner spinner-small" /> : '!'}
                  </div>
                )}

                <div className="history-info">
                  {openable ? (
                    <button
                      type="button"
                      className="history-name"
                      title={name}
                      onClick={() => setViewedId(image.id)}
                    >
                      {name}
                    </button>
                  ) : (
                    <span className="history-name history-name-static" title={name}>
                      {name}
                    </span>
                  )}

                  {completed ? (
                    renderSizes(image)
                  ) : (
                    <span className={`history-meta history-status history-status-${image.status.toLowerCase()}`}>
                      {t(`status.${image.status}` as TranslationKey)}
                      {image.status === 'Failed' && image.errorMessage && <>: {image.errorMessage}</>}
                    </span>
                  )}

                  <span className="history-meta muted">
                    {formatDate(image.createdAt, language)}
                    {image.quality != null && image.quality > 0 && <> · {t('history.quality', { quality: image.quality })}</>}
                    {!isConvert && image.targetFormat && <> · {image.targetFormat.toUpperCase()}</>}
                    {completed && !image.originalUrl && <> · {t('history.originalUnavailable')}</>}
                  </span>
                </div>

                <div className="history-actions">
                  {image.downloadUrl && (
                    <a href={image.downloadUrl} className="btn-secondary btn-small" download>
                      {t('result.download')}
                    </a>
                  )}
                  {image.originalDownloadUrl && (
                    <a href={image.originalDownloadUrl} className="btn-link btn-small" download>
                      {t('history.original')}
                    </a>
                  )}
                  {onDelete && (
                    <button
                      type="button"
                      className="btn-link btn-small btn-danger"
                      onClick={() => onDelete(image)}
                      aria-label={t('history.deleteLabel', { name })}
                    >
                      {t('history.delete')}
                    </button>
                  )}
                </div>
              </li>
            )
          })}
        </ul>
      )}

      {viewedIndex >= 0 && (
        <ImageViewer
          images={viewable}
          index={viewedIndex}
          onNavigate={(index) => setViewedId(viewable[index].id)}
          onClose={() => setViewedId(null)}
        />
      )}
    </section>
  )

  function renderSizes(image: ProcessedImage) {
    const ratio = savingsRatio(image.originalSize, image.resultSize)
    // Conversions show the format next to each size: "PNG 3.2 MB → WEBP 1.1 MB".
    const before = isConvert ? `${formatLabel(image.originalContentType)} ` : ''
    const after = isConvert ? `${formatLabel(image.resultContentType)} ` : ''
    return (
      <span className="history-meta">
        {image.originalSize > 0 && <>{before}{formatBytes(image.originalSize, language, t)} → </>}
        {after}{formatBytes(image.resultSize, language, t)}
        {ratio !== null && ratio > 0 && <span className="history-saved"> −{formatPercent(ratio, language)}</span>}
      </span>
    )
  }
}
