import { Link, NavLink, Outlet, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthContext'
import { useI18n } from '../i18n/I18nContext'
import { LanguageSwitcher } from './LanguageSwitcher'
import { ProfileMenu } from './ProfileMenu'

export function Layout() {
  const { user, status, logout } = useAuth()
  const { t } = useI18n()
  const navigate = useNavigate()

  const handleLogout = async () => {
    try {
      await logout()
    } finally {
      navigate('/login', { replace: true })
    }
  }

  return (
    <div className="layout">
      <header className="layout-header">
        <div className="header-content">
          <Link to="/" className="logo">
            <span className="logo-mark" aria-hidden="true">◧</span>
            <span className="logo-text">{t('app.name')}</span>
          </Link>

          <nav className="header-nav">
            {status === 'authenticated' && user && (
              <>
                <NavLink to="/compress" className="nav-tool">{t('nav.compress')}</NavLink>
                <NavLink to="/convert" className="nav-tool">{t('nav.convert')}</NavLink>
                <NavLink to="/video" className="nav-tool">{t('nav.video')}</NavLink>
                <ProfileMenu username={user.username} onLogout={handleLogout} />
              </>
            )}
            {status === 'anonymous' && (
              <>
                <NavLink to="/login">{t('nav.login')}</NavLink>
                <NavLink to="/register">{t('nav.register')}</NavLink>
              </>
            )}
            {/* Logged-in users change the language in the profile menu. */}
            {!user && <LanguageSwitcher />}
          </nav>
        </div>
      </header>

      <main className="layout-main">
        <Outlet />
      </main>
    </div>
  )
}
