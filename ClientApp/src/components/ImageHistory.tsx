import { useState } from 'react'
import { useI18n } from '../i18n/I18nContext'
import type { TranslationKey } from '../i18n/translations'
import { isInProgress, type CompressedImage } from '../services/api'
import { formatBytes, formatDate, formatPercent, savingsRatio } from '../utils/format'
import { ImageViewer } from './ImageViewer'

export type HistoryStatus = 'loading' | 'ready' | 'error'

interface ImageHistoryProps {
  images: CompressedImage[]
  status: HistoryStatus
  onRetry: () => void
  onDelete?: (image: CompressedImage) => void
  /** Error from the last delete attempt. */
  deleteError?: string | null
}

export function ImageHistory({ images, status, onRetry, onDelete, deleteError }: ImageHistoryProps) {
  const { t, language } = useI18n()
  // Track by id, not index: a new upload is prepended and would shift indexes.
  const [viewedId, setViewedId] = useState<number | null>(null)
  // Only finished images can be opened in the viewer.
  const viewable = images.filter((image) => image.url)
  const viewedIndex = viewedId === null ? -1 : viewable.findIndex((image) => image.id === viewedId)

  return (
    <section className="card history-card" aria-labelledby="history-title">
      <h2 id="history-title">{t('history.title')}</h2>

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

      {status === 'ready' && images.length === 0 && <p className="muted">{t('history.empty')}</p>}

      {images.length > 0 && (
        <ul className="history-list">
          {images.map((image) => {
            const name = image.originalFileName || t('history.untitled')
            const completed = image.status === 'Completed' && image.url
            return (
              <li key={image.id} className="history-item">
                {completed ? (
                  <button
                    type="button"
                    className="history-open"
                    onClick={() => setViewedId(image.id)}
                    aria-label={t('history.open', { name })}
                  >
                    <img src={image.url ?? undefined} alt="" className="history-thumb" loading="lazy" />
                  </button>
                ) : (
                  <div className="history-thumb history-thumb-placeholder" aria-hidden="true">
                    {isInProgress(image) ? <span className="spinner spinner-small" /> : '!'}
                  </div>
                )}

                <div className="history-info">
                  {completed ? (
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
                    {image.quality > 0 && <> · {t('history.quality', { quality: image.quality })}</>}
                    {image.targetFormat && <> · {image.targetFormat.toUpperCase()}</>}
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

  function renderSizes(image: CompressedImage) {
    const ratio = savingsRatio(image.originalSize, image.compressedSize)
    return (
      <span className="history-meta">
        {image.originalSize > 0 && <>{formatBytes(image.originalSize, language, t)} → </>}
        {formatBytes(image.compressedSize, language, t)}
        {ratio !== null && ratio > 0 && <span className="history-saved"> −{formatPercent(ratio, language)}</span>}
      </span>
    )
  }
}
