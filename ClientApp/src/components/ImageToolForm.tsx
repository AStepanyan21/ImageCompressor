import { useState, type FormEvent } from 'react'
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
import { FileDropzone } from './FileDropzone'
import { UploadProgress } from './UploadProgress'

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
  const { t } = useI18n()
  const { handleUnauthorized } = useAuth()

  const [file, setFile] = useState<File | null>(null)
  const isConvert = operation === 'Convert'
  const [quality, setQuality] = useState(isConvert ? DEFAULT_CONVERSION_QUALITY : DEFAULT_QUALITY)
  const [format, setFormat] = useState<OutputFormat>(DEFAULT_CONVERSION_FORMAT)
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
        <FileDropzone
          file={file}
          preview={
            preview && (
              <img
                src={preview}
                alt={t('upload.preview')}
                className="preview-image"
                // Formats like HEIC cannot be previewed by most browsers: hide the broken image.
                onError={(e) => (e.currentTarget.style.visibility = 'hidden')}
              />
            )
          }
          accept="image/*,.heic,.heif,.avif"
          title={t('upload.drop')}
          hint={t('upload.formats')}
          disabled={isLoading}
          onSelect={selectFile}
          onRemove={() => setFile(null)}
        />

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
