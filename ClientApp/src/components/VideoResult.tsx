import { useState } from 'react'
import { useI18n } from '../i18n/I18nContext'
import { isInProgress, type ProcessedVideo } from '../services/api'
import { formatBytes, formatDuration, formatPercent, savingsRatio } from '../utils/format'

interface VideoResultProps {
  video: ProcessedVideo
  /** Cancels processing by deleting the video. */
  onCancel: () => void
}

/** The selected video: processing progress, error, or a player with the result. */
export function VideoResult({ video, onCancel }: VideoResultProps) {
  const { t, language } = useI18n()
  const [playbackFailed, setPlaybackFailed] = useState(false)
  const name = video.originalFileName || t('video.untitled')

  if (isInProgress(video)) {
    // No progress yet: the video waits until the worker finishes the previous ones.
    const isWaiting = video.progress === null
    return (
      <section className="card result-card" aria-label={name}>
        <h2>{t('result.inProgressTitle')}</h2>
        <p className="file-name" title={name}>{name}</p>
        <div className="upload-progress">
          {/* Without a value the bar is indeterminate. */}
          <progress max={100} value={video.progress ?? undefined} aria-label={t('video.progress')} />
          <div className="upload-progress-text">
            <span role="status">{t(isWaiting ? 'video.pending' : 'video.processing')}</span>
            {!isWaiting && <strong>{formatPercent((video.progress ?? 0) / 100, language)}</strong>}
          </div>
        </div>
        <p className="hint">{t('video.canLeave')}</p>
        <button type="button" className="btn-secondary" onClick={onCancel}>
          {t('video.cancel')}
        </button>
      </section>
    )
  }

  if (video.status === 'Failed' || !video.url) {
    return (
      <section className="card result-card" aria-label={name}>
        <h2>{t('result.failedTitle')}</h2>
        <p className="file-name" title={name}>{name}</p>
        <div className="error-message" role="alert">
          {t('video.failed')}
          {video.errorMessage && <div className="result-error-detail">{video.errorMessage}</div>}
        </div>
      </section>
    )
  }

  const ratio = savingsRatio(video.originalSize, video.resultSize)
  const isSmaller = ratio !== null && video.resultSize < video.originalSize

  return (
    <section className="card result-card" aria-label={name}>
      <div className="result-header">
        <h2>{t('result.title')}</h2>
        {isSmaller && (
          <span className="badge badge-success">{t('result.saved', { percent: formatPercent(ratio, language) })}</span>
        )}
      </div>
      <p className="file-name" title={name}>{name}</p>

      {!isSmaller && <p className="hint">{t('video.notSmaller')}</p>}

      {playbackFailed ? (
        <p className="hint">{t('video.noPlayback')}</p>
      ) : (
        <video
          src={video.url}
          className="video-player"
          controls
          playsInline
          preload="metadata"
          aria-label={t('video.player', { name })}
          onError={() => setPlaybackFailed(true)}
        />
      )}

      <dl className="video-details">
        <div>
          <dt>{t('video.size')}</dt>
          <dd>
            {formatBytes(video.originalSize, language, t)} → {formatBytes(video.resultSize, language, t)}
          </dd>
        </div>
        {video.originalWidth && video.resultWidth && (
          <div>
            <dt>{t('video.resolutionLabel')}</dt>
            <dd>
              {video.originalWidth}×{video.originalHeight}
              {video.resultWidth !== video.originalWidth && <> → {video.resultWidth}×{video.resultHeight}</>}
            </dd>
          </div>
        )}
        {video.durationSeconds != null && (
          <div>
            <dt>{t('video.duration')}</dt>
            <dd>{formatDuration(video.durationSeconds)}</dd>
          </div>
        )}
      </dl>

      <div className="result-actions">
        {video.downloadUrl && (
          <a href={video.downloadUrl} className="btn-primary" download>
            {t('result.download')}
          </a>
        )}
        <a href={video.originalDownloadUrl} className="btn-secondary" download>
          {t('result.downloadOriginal')}
        </a>
      </div>
    </section>
  )
}
