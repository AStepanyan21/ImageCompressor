import { useI18n } from '../i18n/I18nContext'
import { useObjectUrl } from '../hooks'
import { isInProgress, type ProcessedImage } from '../services/api'
import { canPreview, formatBytes, formatLabel, formatPercent, savingsRatio } from '../utils/format'
import { ImageCompare } from './ImageCompare'

interface ProcessingResultProps {
  image: ProcessedImage
  originalFile: File
}

/** Latest compression or conversion: progress, error, or a before/after comparison. */
export function ProcessingResult({ image, originalFile }: ProcessingResultProps) {
  const { t, language } = useI18n()
  const originalPreview = useObjectUrl(originalFile)
  const isConvert = image.operation === 'Convert'

  if (isInProgress(image)) {
    return (
      <section className="card result-card" aria-live="polite">
        <h2>{t('result.inProgressTitle')}</h2>
        <p className="result-status" role="status">
          <span className="spinner spinner-small" aria-hidden="true" />{' '}
          {isConvert
            ? t(image.status === 'Pending' ? 'convert.pending' : 'convert.processing')
            : t(image.status === 'Pending' ? 'result.pending' : 'result.processing')}
        </p>
      </section>
    )
  }

  if (image.status === 'Failed' || !image.url) {
    return (
      <section className="card result-card" aria-live="polite">
        <h2>{t(isConvert ? 'convert.failedTitle' : 'result.failedTitle')}</h2>
        <div className="error-message" role="alert">
          {t(isConvert ? 'convert.failed' : 'result.failed')}
          {image.errorMessage && <div className="result-error-detail">{image.errorMessage}</div>}
        </div>
      </section>
    )
  }

  const ratio = savingsRatio(image.originalSize, image.resultSize)
  const isSmaller = ratio !== null && image.resultSize < image.originalSize
  const resultLabel = t(isConvert ? 'result.converted' : 'result.compressed')
  const originalLabel = isConvert
    ? `${t('result.original')} · ${formatLabel(image.originalContentType)}`
    : t('result.original')
  // TIFF/HEIC cannot be shown by most browsers: no comparison then.
  const showCompare = Boolean(originalPreview) && canPreview(image.originalContentType) && canPreview(image.resultContentType)
  const resultSizeLabel = isConvert ? `${resultLabel} · ${formatLabel(image.resultContentType)}` : resultLabel

  return (
    <section className="card result-card" aria-live="polite">
      <div className="result-header">
        <h2>{t('result.title')}</h2>
        <div className="result-badges">
          {isConvert && (
            <span className="badge badge-accent">
              {formatLabel(image.originalContentType)} → {formatLabel(image.resultContentType)}
            </span>
          )}
          {isSmaller && <span className="badge badge-success">{t('result.saved', { percent: formatPercent(ratio, language) })}</span>}
        </div>
      </div>

      {!isSmaller && !isConvert && <p className="hint">{t('result.notSmaller')}</p>}

      {!canPreview(image.resultContentType) && (
        <p className="hint">{t('result.noPreview', { format: formatLabel(image.resultContentType) })}</p>
      )}

      {showCompare && originalPreview && (
        <ImageCompare
          beforeSrc={originalPreview}
          afterSrc={image.url}
          beforeLabel={t('result.original')}
          afterLabel={resultLabel}
        />
      )}

      <div className="comparison-sizes">
        <span>
          {originalLabel}: <strong>{formatBytes(image.originalSize, language, t)}</strong>
        </span>
        {showCompare && <span className="hint">{t('compare.hint')}</span>}
        <span>
          {resultSizeLabel}: <strong>{formatBytes(image.resultSize, language, t)}</strong>
        </span>
      </div>

      <div className="result-actions">
        {image.downloadUrl && (
          <a href={image.downloadUrl} className="btn-primary" download>
            {t('result.download')}
          </a>
        )}
        {image.originalDownloadUrl && (
          <a href={image.originalDownloadUrl} className="btn-secondary" download>
            {t('result.downloadOriginal')}
          </a>
        )}
      </div>
    </section>
  )
}
