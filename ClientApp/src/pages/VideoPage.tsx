import { useRef, useState } from 'react'
import { VideoForm } from '../components/VideoForm'
import { VideoHistory } from '../components/VideoHistory'
import { VideoResult } from '../components/VideoResult'
import { useI18n } from '../i18n/I18nContext'
import type { TranslationKey } from '../i18n/translations'
import { useImageUpdates } from '../realtime/useImageUpdates'
import { VideoService, type ProcessedVideo } from '../services/api'
import { useProcessingHistory } from '../useProcessingHistory'

const loadVideos = () => VideoService.list()

/** Video compression: upload form, the selected video and the history. */
export function VideoPage() {
  const { t } = useI18n()
  const history = useProcessingHistory<ProcessedVideo>(loadVideos, VideoService)
  const [selectedId, setSelectedId] = useState<number | null>(null)
  const resultRef = useRef<HTMLDivElement>(null)

  useImageUpdates({ onVideoUpdated: history.applyUpdate, onReconnected: history.refresh })

  const handleUploaded = (video: ProcessedVideo) => {
    history.applyUpdate(video)
    setSelectedId(video.id)
  }

  const handleOpen = (video: ProcessedVideo) => {
    setSelectedId(video.id)
    // The player is above the history, possibly out of view.
    requestAnimationFrame(() => resultRef.current?.scrollIntoView?.({ behavior: 'smooth', block: 'nearest' }))
  }

  const confirmRemove = (video: ProcessedVideo, message: TranslationKey) => {
    const name = video.originalFileName || t('video.untitled')
    if (window.confirm(t(message, { name }))) history.remove(video.id)
  }

  const selected = history.items.find((video) => video.id === selectedId)

  return (
    <div className="upload-page">
      <div className="upload-grid">
        <VideoForm onUploaded={handleUploaded} />
        {selected && (
          <div ref={resultRef} className="video-result">
            {/* key: the playback state belongs to one video */}
            <VideoResult
              key={selected.id}
              video={selected}
              onCancel={() => confirmRemove(selected, 'video.cancelConfirm')}
            />
          </div>
        )}
      </div>
      <VideoHistory
        videos={history.items}
        status={history.status}
        onRetry={history.retry}
        onOpen={handleOpen}
        onDelete={(video) => confirmRemove(video, 'history.deleteConfirm')}
        deleteFailed={history.deleteFailed}
      />
    </div>
  )
}
