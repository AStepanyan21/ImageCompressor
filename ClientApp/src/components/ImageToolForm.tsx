import { useRef, useState, type ChangeEvent, type DragEvent, type FormEvent } from 'react'
import { useAuth } from '../auth/AuthContext'
import { useI18n } from '../i18n/I18nContext'
import { useObjectUrl } from '../hooks'
import {
  ApiError,
  FORMAT_MIME_TYPES,
  ImageService,
  isLossyFormat,
  MAX_FILE_SIZE,
  OUTPUT_FORMATS,
  type ImageOperation,
  type OutputFormat,
  type ProcessedImage,
} from '../services/api'
import { getErrorMessage, isUnauthorized } from '../utils/errors'
import { formatBytes, formatPercent } from '../utils/format'

export const DEFAULT_QUALITY = 75
export const DEFAULT_CONVERSION_QUALITY = 90
export const DEFAULT_CONVERSION_FORMAT: OutputFormat = 'webp'

/** Browsers often report an empty or generic MIME type for these, so the extension is checked too. */
const EXTRA_IMAGE_EXTENSIONS = /\.(heic|heif|avif)$/i

function isImageFile(file: File): boolean {
  return file.type.startsWith('image/') || EXTRA_IMAGE_EXTENSIONS.test(file.name)
}

interface ImageToolFormProps {
  operation: ImageOperation
  /** Called when the original is uploaded and queued; processing continues in the background. */
  onUploaded: (image: ProcessedImage, originalFile: File) => void
}

/** Compression form (quality only) or conversion form (target format, plus quality for lossy formats). */
export function ImageToolForm({ operation, onUploaded }: ImageToolFormProps) {
  const { t, language } = useI18n()
  const { handleUnauthorized } = useAuth()
  const fileInputRef = useRef<HTMLInputElement>(null)

  const [file, setFile] = useState<File | null>(null)
  const isConvert = operation === 'Convert'
  const [quality, setQuality] = useState(isConvert ? DEFAULT_CONVERSION_QUALITY : DEFAULT_QUALITY)
  const [format, setFormat] = useState<OutputFormat>(DEFAULT_CONVERSION_FORMAT)
  const [isDragging, setIsDragging] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [isLoading, setIsLoading] = useState(false)
  /** Sent share of the file, from 0 to 1. */
  const [progress, setProgress] = useState(0)
  const preview = useObjectUrl(file)

  const selectFile = (selected: File | undefined) => {
    if (!selected) return
    if (!isImageFile(selected)) {
      setError(t('upload.invalidType'))
      return
    }
    if (selected.size > MAX_FILE_SIZE) {
      setError(t('upload.tooLarge'))
      return
    }
    setError(null)
    setFile(selected)
  }

  const handleFileChange = (e: ChangeEvent<HTMLInputElement>) => {
    selectFile(e.target.files?.[0])
    // Reset so that picking the same file again still triggers onChange.
    e.target.value = ''
  }

  const handleDragOver = (e: DragEvent) => {
    e.preventDefault()
    if (!isLoading) setIsDragging(true)
  }

  const handleDrop = (e: DragEvent) => {
    e.preventDefault()
    setIsDragging(false)
    if (!isLoading) selectFile(e.dataTransfer.files?.[0])
  }

  const showQuality = !isConvert || isLossyFormat(format)
  // Converting a file to its own format is pointless (the API rejects it too).
  const sameFormat = isConvert && file !== null && file.type === FORMAT_MIME_TYPES[format]

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault()
    if (!file || sameFormat) return

    setError(null)
    setProgress(0)
    setIsLoading(true)
    try {
      const image = isConvert
        ? await ImageService.convert(file, format, isLossyFormat(format) ? quality : null, setProgress)
        : await ImageService.compress(file, quality, setProgress)
      onUploaded(image, file)
    } catch (err) {
      if (isUnauthorized(err)) {
        handleUnauthorized()
        return
      }
      if (err instanceof ApiError && err.status === 400 && err.message.includes('already in')) {
        setError(t('convert.sameFormat', { format: format.toUpperCase() }))
        return
      }
      if (err instanceof ApiError && err.status === 400 && err.message.includes('megapixels')) {
        setError(err.message)
        return
      }
      setError(getErrorMessage(err, t, { 400: 'upload.unsupported', 413: 'upload.tooLarge', 503: 'upload.queueUnavailable' }))
    } finally {
      setIsLoading(false)
    }
  }

  const openFilePicker = () => fileInputRef.current?.click()

  return (
    <div className="card upload-card">
      <h2>{t(isConvert ? 'convert.title' : 'compress.title')}</h2>
      <p className="card-subtitle">{t(isConvert ? 'convert.subtitle' : 'compress.subtitle')}</p>

      {error && (
        <div className="error-message" role="alert">
          {error}
        </div>
      )}

      <form onSubmit={handleSubmit} className="upload-form">
        <input
          type="file"
          ref={fileInputRef}
          accept="image/*,.heic,.heif,.avif"
          onChange={handleFileChange}
          disabled={isLoading}
          className="visually-hidden"
          data-testid="file-input"
          tabIndex={-1}
        />

        <div
          className={`dropzone${isDragging ? ' dragging' : ''}${file ? ' has-file' : ''}`}
          onDragOver={handleDragOver}
          onDragLeave={() => setIsDragging(false)}
          onDrop={handleDrop}
        >
          {file && preview ? (
            <div className="dropzone-preview">
              <img
                src={preview}
                alt={t('upload.preview')}
                className="preview-image"
                // Formats like HEIC cannot be previewed by most browsers: hide the broken image.
                onError={(e) => (e.currentTarget.style.visibility = 'hidden')}
              />
              <div className="file-info">
                <span className="file-name" title={file.name}>{file.name}</span>
                <span className="file-size">{formatBytes(file.size, language, t)}</span>
              </div>
              <div className="file-actions">
                <button type="button" onClick={openFilePicker} className="btn-secondary btn-small" disabled={isLoading}>
                  {t('upload.change')}
                </button>
                <button type="button" onClick={() => setFile(null)} className="btn-link" disabled={isLoading}>
                  {t('upload.remove')}
                </button>
              </div>
            </div>
          ) : (
            <div className="dropzone-empty">
              <span className="dropzone-icon" aria-hidden="true">⇪</span>
              <p>{t('upload.drop')}</p>
              <p className="muted">{t('upload.or')}</p>
              <button type="button" onClick={openFilePicker} className="btn-secondary" disabled={isLoading}>
                {t('upload.choose')}
              </button>
              <p className="hint">{t('upload.formats')}</p>
            </div>
          )}
        </div>

        {isConvert && (
          <div className="format-control">
            <label htmlFor="format">{t('convert.format')}</label>
            <select
              id="format"
              value={format}
              onChange={(e) => setFormat(e.target.value as OutputFormat)}
              disabled={isLoading}
            >
              {OUTPUT_FORMATS.map((value) => (
                <option key={value} value={value}>
                  {value.toUpperCase()}
                </option>
              ))}
            </select>
            <p className="hint">{t(isLossyFormat(format) ? 'convert.lossyHint' : 'convert.losslessHint')}</p>
            {sameFormat && (
              <p className="hint hint-warning" role="status">
                {t('convert.sameFormat', { format: format.toUpperCase() })}
              </p>
            )}
          </div>
        )}

        {showQuality && (
          <div className="quality-control">
            <div className="quality-header">
              <label htmlFor="quality">{t('upload.quality')}</label>
              <output htmlFor="quality" className="quality-value">{quality}</output>
            </div>
            <input
              id="quality"
              type="range"
              min={1}
              max={100}
              step={1}
              value={quality}
              onChange={(e) => setQuality(Number(e.target.value))}
              disabled={isLoading}
            />
            <p className="hint">{t(isConvert ? 'convert.qualityHint' : 'upload.qualityHint')}</p>
          </div>
        )}

        {isLoading && file && <UploadProgress ratio={progress} fileSize={file.size} />}

        <button type="submit" disabled={!file || sameFormat || isLoading} className="btn-primary btn-block">
          {isLoading ? (
            <>
              <span className="spinner spinner-small" aria-hidden="true" /> {t(progress < 1 ? 'upload.submitting' : 'upload.saving')}
            </>
          ) : (
            t(isConvert ? 'convert.submit' : 'compress.submit')
          )}
        </button>
      </form>
    </div>
  )
}

/** Progress bar of the upload; once everything is sent, the server still has to store the original. */
function UploadProgress({ ratio, fileSize }: { ratio: number; fileSize: number }) {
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
