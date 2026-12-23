import { useState, type FormEvent } from 'react'
import { useAuth } from '../auth/AuthContext'
import { useI18n } from '../i18n/I18nContext'
import { useObjectUrl } from '../hooks'
import {
  MAX_FILE_SIZE,
  VIDEO_PRESETS,
  VIDEO_RESOLUTIONS,
  VideoService,
  type ProcessedVideo,
  type VideoPreset,
} from '../services/api'
import { getErrorMessage, isUnauthorized } from '../utils/errors'
import { FileDropzone } from './FileDropzone'
import { UploadProgress } from './UploadProgress'

/** Containers the API accepts. By extension too: browsers often report no MIME type for MKV. */
const VIDEO_EXTENSIONS = /\.(mp4|m4v|mov|mkv|webm)$/i
const VIDEO_TYPES = ['video/mp4', 'video/quicktime', 'video/x-matroska', 'video/webm']

const isVideoFile = (file: File) => VIDEO_TYPES.includes(file.type) || VIDEO_EXTENSIONS.test(file.name)

interface VideoFormProps {
  /** Called when the original is uploaded and queued; processing continues in the background. */
  onUploaded: (video: ProcessedVideo) => void
}

export function VideoForm({ onUploaded }: VideoFormProps) {
  const { t } = useI18n()
  const { handleUnauthorized } = useAuth()
  const [file, setFile] = useState<File | null>(null)
  const [preset, setPreset] = useState<VideoPreset>('balanced')
  const [maxResolution, setMaxResolution] = useState<number | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [isLoading, setIsLoading] = useState(false)
  /** Sent share of the file, from 0 to 1. */
  const [progress, setProgress] = useState(0)
  const preview = useObjectUrl(file)

  const selectFile = (selected: File | undefined) => {
    if (!selected) return
    if (!isVideoFile(selected)) {
      setError(t('video.invalidType'))
      return
    }
    if (selected.size > MAX_FILE_SIZE) {
      setError(t('upload.tooLarge'))
      return
    }
    setError(null)
    setFile(selected)
  }

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault()
    if (!file) return

    setError(null)
    setProgress(0)
    setIsLoading(true)
    try {
      onUploaded(await VideoService.compress(file, preset, maxResolution, setProgress))
      setFile(null)
    } catch (err) {
      if (isUnauthorized(err)) {
        handleUnauthorized()
        return
      }
      setError(getErrorMessage(err, t, { 400: 'video.unsupported', 413: 'upload.tooLarge' }))
    } finally {
      setIsLoading(false)
    }
  }

  return (
    <div className="card upload-card">
      <h2>{t('video.title')}</h2>
      <p className="card-subtitle">{t('video.subtitle')}</p>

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
              <video
                // key: a hidden preview of the previous file must not hide this one
                key={preview}
                src={preview}
                className="preview-image"
                controls
                muted
                playsInline
                preload="metadata"
                aria-label={t('upload.preview')}
                // MKV and some codecs cannot be played by the browser, but can be compressed.
                onError={(e) => (e.currentTarget.style.display = 'none')}
              />
            )
          }
          accept="video/mp4,video/quicktime,video/x-matroska,video/webm,.mp4,.m4v,.mov,.mkv,.webm"
          title={t('video.drop')}
          hint={t('video.formats')}
          disabled={isLoading}
          onSelect={selectFile}
          onRemove={() => setFile(null)}
        />

        <fieldset className="preset-control" disabled={isLoading}>
          <legend>{t('upload.quality')}</legend>
          {VIDEO_PRESETS.map((value) => (
            <label key={value} className={`preset-option${value === preset ? ' selected' : ''}`}>
              <input
                type="radio"
                name="preset"
                value={value}
                checked={value === preset}
                onChange={() => setPreset(value)}
              />
              <span>
                <strong>{t(`video.preset.${value}`)}</strong>
                <span className="hint">{t(`video.preset.${value}.hint`)}</span>
              </span>
            </label>
          ))}
        </fieldset>

        <div className="format-control">
          <label htmlFor="resolution">{t('video.resolution')}</label>
          <select
            id="resolution"
            value={maxResolution ?? ''}
            onChange={(e) => setMaxResolution(e.target.value ? Number(e.target.value) : null)}
            disabled={isLoading}
          >
            <option value="">{t('video.resolution.original')}</option>
            {VIDEO_RESOLUTIONS.map((value) => (
              <option key={value} value={value}>
                {t('video.resolution.max', { value })}
              </option>
            ))}
          </select>
        </div>

        {isLoading && file && <UploadProgress ratio={progress} fileSize={file.size} />}

        <button type="submit" disabled={!file || isLoading} className="btn-primary btn-block">
          {isLoading ? (
            <>
              <span className="spinner spinner-small" aria-hidden="true" />{' '}
              {t(progress < 1 ? 'upload.submitting' : 'upload.saving')}
            </>
          ) : (
            t('video.submit')
          )}
        </button>
      </form>
    </div>
  )
}
