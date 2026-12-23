import { useI18n } from '../i18n/I18nContext'
import { formatBytes, formatPercent } from '../utils/format'

/** Progress bar of an upload; once everything is sent, the server still has to store the original. */
export function UploadProgress({ ratio, fileSize }: { ratio: number; fileSize: number }) {
  const { t, language } = useI18n()
  // Rounded down, so that 100% appears only when the whole file is sent.
  const percent = Math.floor(ratio * 100)

  return (
    <div className="upload-progress">
      <progress max={100} value={percent} aria-label={t('upload.progress')} />
      <div className="upload-progress-text">
        <span>
          {t('upload.progressSize', {
            sent: formatBytes(ratio * fileSize, language, t),
            total: formatBytes(fileSize, language, t),
          })}
        </span>
        <strong>{formatPercent(percent / 100, language)}</strong>
      </div>
    </div>
  )
}
