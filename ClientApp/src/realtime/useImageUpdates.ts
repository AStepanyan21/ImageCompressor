import { useEffect, useLayoutEffect, useRef } from 'react'
import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'
import type { ProcessedImage, ProcessedVideo } from '../services/api'

/** Same-origin hub (Vite proxies /hubs in dev), so the HttpOnly auth cookie is sent with the connection. */
export const IMAGE_HUB_URL = '/hubs/images'
const IMAGE_UPDATED = 'imageUpdated'
const VIDEO_UPDATED = 'videoUpdated'

interface ImageUpdatesHandlers {
  /** Called with the full updated image whenever its processing status changes. */
  onImageUpdated?: (image: ProcessedImage) => void
  /** Called with the full updated video whenever its status or progress changes. */
  onVideoUpdated?: (video: ProcessedVideo) => void
  /** Called after a dropped connection is restored: events may have been missed meanwhile. */
  onReconnected?: () => void
}

/** Subscribes to image and video processing notifications for the current user while the component is mounted. */
export function useImageUpdates(handlers: ImageUpdatesHandlers) {
  // Keep the latest handlers without reconnecting on every render.
  const handlersRef = useRef(handlers)
  useLayoutEffect(() => {
    handlersRef.current = handlers
  })

  useEffect(() => {
    let connection: HubConnection
    try {
      connection = new HubConnectionBuilder()
        .withUrl(new URL(IMAGE_HUB_URL, window.location.origin).toString())
        .withAutomaticReconnect()
        .configureLogging(LogLevel.Warning)
        .build()
    } catch {
      // Live updates are an enhancement: the page still works (and polls) without them.
      return
    }

    // The handler must not return a value: SignalR would treat it as a client result the server did not ask for.
    connection.on(IMAGE_UPDATED, (image: ProcessedImage) => {
      handlersRef.current.onImageUpdated?.(image)
    })
    connection.on(VIDEO_UPDATED, (video: ProcessedVideo) => {
      handlersRef.current.onVideoUpdated?.(video)
    })
    connection.onreconnected(() => handlersRef.current.onReconnected?.())

    // A failed start is not fatal: the page also polls images that are still in progress.
    connection.start().catch(() => {})

    return () => {
      connection.stop().catch(() => {})
    }
  }, [])
}
