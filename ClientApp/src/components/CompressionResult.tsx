import { useI18n } from '../i18n/I18nContext'
import { useObjectUrl } from '../hooks'
import { isInProgress, type CompressedImage } from '../services/api'
import { formatBytes, formatPercent, savingsRatio } from '../utils/format'
import { ImageCompare } from './ImageCompare'

interface CompressionResultProps {
  image: CompressedImage
  originalFile: File
}

export function CompressionResult({ image, originalFile }: CompressionResultProps) {
  const { t, language } = useI18n()
  const originalPreview = useObjectUrl(originalFile)

  if (isInProgress(image)) {
    return (
      <section className="card result-card" aria-live="polite">
        <h2>{t('result.inProgressTitle')}</h2>
        <p className="result-status" role="status">
          <span className="spinner spinner-small" aria-hidden="true" />{' '}
          {t(image.status === 'Pending' ? 'result.pending' : 'result.processing')}
        </p>
      </section>
    )
  }

  if (image.status === 'Failed' || !image.url) {
    return (
      <section className="card result-card" aria-live="polite">
        <h2>{t('result.failedTitle')}</h2>
        <div className="error-message" role="alert">
          {t('result.failed')}
          {image.errorMessage && <div className="result-error-detail">{image.errorMessage}</div>}
        </div>
      </section>
    )
  }

  const converted = Boolean(image.targetFormat) && image.contentType !== image.originalContentType
  const ratio = savingsRatio(image.originalSize, image.compressedSize)
  const isSmaller = ratio !== null && image.compressedSize < image.originalSize

  return (
    <section className="card result-card" aria-live="polite">
      <div className="result-header">
        <h2>{t('result.title')}</h2>
        <div className="result-badges">
          {converted && image.targetFormat && (
            <span className="badge badge-accent">{t('result.converted', { format: image.targetFormat.toUpperCase() })}</span>
          )}
          {isSmaller && <span className="badge badge-success">{t('result.saved', { percent: formatPercent(ratio, language) })}</span>}
        </div>
      </div>

      {!isSmaller && !converted && <p className="hint">{t('result.notSmaller')}</p>}

      {originalPreview && (
        <ImageCompare
          beforeSrc={originalPreview}
          afterSrc={image.url}
          beforeLabel={t('result.original')}
          afterLabel={t('result.compressed')}
        />
      )}

      <div className="comparison-sizes">
        <span>
          {t('result.original')}: <strong>{formatBytes(image.originalSize, language, t)}</strong>
        </span>
        <span className="hint">{t('compare.hint')}</span>
        <span>
          {t('result.compressed')}: <strong>{formatBytes(image.compressedSize, language, t)}</strong>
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
