import { useI18n } from '../i18n/I18nContext'
import { isInProgress, type ProcessedVideo } from '../services/api'
import type { HistoryStatus } from '../useProcessingHistory'
import { formatBytes, formatDate, formatDuration, formatPercent, savingsRatio } from '../utils/format'

interface VideoHistoryProps {
  videos: ProcessedVideo[]
  status: HistoryStatus
  onRetry: () => void
  onOpen: (video: ProcessedVideo) => void
  onDelete: (video: ProcessedVideo) => void
  deleteFailed: boolean
}

export function VideoHistory({ videos, status, onRetry, onOpen, onDelete, deleteFailed }: VideoHistoryProps) {
  const { t, language } = useI18n()

  const renderState = (video: ProcessedVideo) => {
    if (video.status === 'Completed') {
      const ratio = savingsRatio(video.originalSize, video.resultSize)
      return (
        <span className="history-meta">
          {formatBytes(video.originalSize, language, t)} → {formatBytes(video.resultSize, language, t)}
          {ratio !== null && ratio > 0 && <span className="history-saved"> −{formatPercent(ratio, language)}</span>}
        </span>
      )
    }
    return (
      <span className={`history-meta history-status history-status-${video.status.toLowerCase()}`}>
        {video.status === 'Failed' && <>{t('status.Failed')}{video.errorMessage && <>: {video.errorMessage}</>}</>}
        {isInProgress(video) && (video.progress === null
          ? t('status.Pending')
          : <>{t('status.Processing')} · {formatPercent(video.progress / 100, language)}</>)}
      </span>
    )
  }

  return (
    <section className="card history-card" aria-labelledby="history-title">
      <h2 id="history-title">{t('video.historyTitle')}</h2>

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

      {deleteFailed && (
        <div className="error-message" role="alert">
          {t('video.deleteError')}
        </div>
      )}

      {status === 'ready' && videos.length === 0 && <p className="muted">{t('video.historyEmpty')}</p>}

      {videos.length > 0 && (
        <ul className="history-list">
          {videos.map((video) => {
            const name = video.originalFileName || t('video.untitled')
            return (
              <li key={video.id} className="history-item">
                <div
                  className={`history-thumb history-thumb-placeholder${video.status === 'Failed' ? '' : ' history-thumb-format'}`}
                  aria-hidden="true"
                >
                  {isInProgress(video) ? <span className="spinner spinner-small" /> : video.status === 'Failed' ? '!' : '▶'}
                </div>

                <div className="history-info">
                  <button
                    type="button"
                    className="history-name"
                    title={name}
                    onClick={() => onOpen(video)}
                    aria-label={t('history.open', { name })}
                  >
                    {name}
                  </button>
                  {renderState(video)}
                  <span className="history-meta muted">
                    {formatDate(video.createdAt, language)}
                    {' · '}{t(`video.preset.${video.preset}`)}
                    {video.maxResolution && <> · {video.maxResolution}p</>}
                    {video.durationSeconds != null && <> · {formatDuration(video.durationSeconds)}</>}
                  </span>
                </div>

                <div className="history-actions">
                  {video.downloadUrl && (
                    <a href={video.downloadUrl} className="btn-secondary btn-small" download>
                      {t('result.download')}
                    </a>
                  )}
                  <a href={video.originalDownloadUrl} className="btn-link btn-small" download>
                    {t('history.original')}
                  </a>
                  <button
                    type="button"
                    className="btn-link btn-small btn-danger"
                    onClick={() => onDelete(video)}
                    aria-label={t('history.deleteLabel', { name })}
                  >
                    {t('history.delete')}
                  </button>
                </div>
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}
