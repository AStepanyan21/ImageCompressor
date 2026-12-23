import { useRef, useState, type ChangeEvent, type DragEvent, type ReactNode } from 'react'
import { useI18n } from '../i18n/I18nContext'
import { formatBytes } from '../utils/format'

interface FileDropzoneProps {
  file: File | null
  /** Preview of the selected file. */
  preview: ReactNode
  accept: string
  title: string
  hint: string
  disabled: boolean
  onSelect: (file: File | undefined) => void
  onRemove: () => void
}

/** File picker with drag & drop; shows the selected file with its preview. */
export function FileDropzone({ file, preview, accept, title, hint, disabled, onSelect, onRemove }: FileDropzoneProps) {
  const { t, language } = useI18n()
  const inputRef = useRef<HTMLInputElement>(null)
  const [isDragging, setIsDragging] = useState(false)

  const openFilePicker = () => inputRef.current?.click()

  const handleChange = (e: ChangeEvent<HTMLInputElement>) => {
    onSelect(e.target.files?.[0])
    // Reset so that picking the same file again still triggers onChange.
    e.target.value = ''
  }

  const handleDragOver = (e: DragEvent) => {
    e.preventDefault()
    if (!disabled) setIsDragging(true)
  }

  const handleDrop = (e: DragEvent) => {
    e.preventDefault()
    setIsDragging(false)
    if (!disabled) onSelect(e.dataTransfer.files?.[0])
  }

  return (
    <>
      <input
        type="file"
        ref={inputRef}
        accept={accept}
        onChange={handleChange}
        disabled={disabled}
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
        {file ? (
          <div className="dropzone-preview">
            {preview}
            <div className="file-info">
              <span className="file-name" title={file.name}>{file.name}</span>
              <span className="file-size">{formatBytes(file.size, language, t)}</span>
            </div>
            <div className="file-actions">
              <button type="button" onClick={openFilePicker} className="btn-secondary btn-small" disabled={disabled}>
                {t('upload.change')}
              </button>
              <button type="button" onClick={onRemove} className="btn-link" disabled={disabled}>
                {t('upload.remove')}
              </button>
            </div>
          </div>
        ) : (
          <div className="dropzone-empty">
            <span className="dropzone-icon" aria-hidden="true">⇪</span>
            <p>{title}</p>
            <p className="muted">{t('upload.or')}</p>
            <button type="button" onClick={openFilePicker} className="btn-secondary" disabled={disabled}>
              {t('upload.choose')}
            </button>
            <p className="hint">{hint}</p>
          </div>
        )}
      </div>
    </>
  )
}
