import { useEffect, useRef, useState, type FocusEvent, type KeyboardEvent } from 'react'
import { useI18n } from '../i18n/I18nContext'
import { LanguageSwitcher } from './LanguageSwitcher'

interface ProfileMenuProps {
  username: string
  onLogout: () => void
}

/** The user name in the header; opens a dropdown with the language and logout. */
export function ProfileMenu({ username, onLogout }: ProfileMenuProps) {
  const { t } = useI18n()
  const [isOpen, setIsOpen] = useState(false)
  const rootRef = useRef<HTMLDivElement>(null)
  const buttonRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (!isOpen) return
    const handlePointerDown = (e: PointerEvent) => {
      if (!rootRef.current?.contains(e.target as Node)) setIsOpen(false)
    }
    document.addEventListener('pointerdown', handlePointerDown)
    return () => document.removeEventListener('pointerdown', handlePointerDown)
  }, [isOpen])

  const handleKeyDown = (e: KeyboardEvent) => {
    if (e.key !== 'Escape' || !isOpen) return
    setIsOpen(false)
    buttonRef.current?.focus()
  }

  // Close when Tab moves the focus out. Without a new target (Safari does not focus clicked buttons) keep it open.
  const handleBlur = (e: FocusEvent) => {
    if (e.relatedTarget && !rootRef.current?.contains(e.relatedTarget)) setIsOpen(false)
  }

  return (
    <div className="profile-menu" ref={rootRef} onKeyDown={handleKeyDown} onBlur={handleBlur}>
      <button
        type="button"
        ref={buttonRef}
        className="profile-button"
        title={username}
        aria-expanded={isOpen}
        aria-controls="profile-dropdown"
        onClick={() => setIsOpen((open) => !open)}
      >
        <span className="profile-name">{username}</span>
        <span className="profile-arrow" aria-hidden="true" />
      </button>

      {isOpen && (
        <div id="profile-dropdown" className="profile-dropdown" role="group" aria-label={t('nav.profile')}>
          <div className="profile-row">
            <span>{t('language.label')}</span>
            <LanguageSwitcher />
          </div>
          <button type="button" className="profile-logout" onClick={onLogout}>
            {t('nav.logout')}
          </button>
        </div>
      )}
    </div>
  )
}
