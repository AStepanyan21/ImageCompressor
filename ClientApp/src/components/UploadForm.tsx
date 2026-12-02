import { useRef, useState, type ChangeEvent, type DragEvent, type FormEvent } from 'react'
import { useAuth } from '../auth/AuthContext'
import { useI18n } from '../i18n/I18nContext'
import { useObjectUrl } from '../hooks'
import { ApiError, ImageService, MAX_FILE_SIZE, OUTPUT_FORMATS, type CompressedImage, type OutputFormat } from '../services/api'
import { getErrorMessage, isUnauthorized } from '../utils/errors'
import { formatBytes } from '../utils/format'

export const DEFAULT_QUALITY = 75

/** Browsers often report an empty or generic MIME type for these, so the extension is checked too. */
const EXTRA_IMAGE_EXTENSIONS = /\.(heic|heif|avif)$/i

function isImageFile(file: File): boolean {
  return file.type.startsWith('image/') || EXTRA_IMAGE_EXTENSIONS.test(file.name)
}

interface UploadFormProps {
  /** Called when the original is uploaded and queued; compression continues in the background. */
  onUploaded: (image: CompressedImage, originalFile: File) => void
}

export function UploadForm({ onUploaded }: UploadFormProps) {
  const { t, language } = useI18n()
  const { handleUnauthorized } = useAuth()
  const fileInputRef = useRef<HTMLInputElement>(null)

  const [file, setFile] = useState<File | null>(null)
  const [quality, setQuality] = useState(DEFAULT_QUALITY)
  const [format, setFormat] = useState<OutputFormat | null>(null)
  const [isDragging, setIsDragging] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [isLoading, setIsLoading] = useState(false)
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

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault()
    if (!file) return

    setError(null)
    setIsLoading(true)
    try {
      const image = await ImageService.upload(file, quality, format)
      onUploaded(image, file)
    } catch (err) {
      if (isUnauthorized(err)) {
        handleUnauthorized()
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
      <h2>{t('upload.title')}</h2>
      <p className="card-subtitle">{t('app.tagline')}</p>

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
          <p className="hint">{t('upload.qualityHint')}</p>
        </div>

        <div className="format-control">
          <label htmlFor="format">{t('upload.format')}</label>
          <select
            id="format"
            value={format ?? ''}
            onChange={(e) => setFormat((e.target.value || null) as OutputFormat | null)}
            disabled={isLoading}
          >
            <option value="">{t('upload.formatKeep')}</option>
            {OUTPUT_FORMATS.map((value) => (
              <option key={value} value={value}>
                {value.toUpperCase()}
              </option>
            ))}
          </select>
          <p className="hint">{t('upload.formatHint')}</p>
        </div>

        <button type="submit" disabled={!file || isLoading} className="btn-primary btn-block">
          {isLoading ? (
            <>
              <span className="spinner spinner-small" aria-hidden="true" /> {t('upload.submitting')}
            </>
          ) : (
            t('upload.submit')
          )}
        </button>
      </form>
    </div>
  )
}
