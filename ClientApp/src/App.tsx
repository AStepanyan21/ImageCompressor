import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom'
import { AuthProvider } from './auth/AuthContext'
import { HomeRedirect, ProtectedRoute, PublicOnlyRoute } from './auth/RouteGuards'
import { Layout } from './components/Layout'
import { I18nProvider } from './i18n/I18nContext'
import { Login } from './pages/Login'
import { Register } from './pages/Register'
import { ImageToolPage } from './pages/ImageToolPage'
import { VideoPage } from './pages/VideoPage'
import './App.css'

export function AppRoutes() {
  return (
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<HomeRedirect />} />
        <Route element={<PublicOnlyRoute />}>
          <Route path="login" element={<Login />} />
          <Route path="register" element={<Register />} />
        </Route>
        <Route element={<ProtectedRoute />}>
          {/* key: switching tabs must not keep the other page's form and history state */}
          <Route path="compress" element={<ImageToolPage key="compress" operation="Compress" />} />
          <Route path="convert" element={<ImageToolPage key="convert" operation="Convert" />} />
          <Route path="video" element={<VideoPage />} />
          {/* Old bookmark from before compression and conversion were split. */}
          <Route path="upload" element={<Navigate to="/compress" replace />} />
        </Route>
        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
  )
}

export default function App() {
  return (
    <I18nProvider>
      <AuthProvider>
        <BrowserRouter>
          <AppRoutes />
        </BrowserRouter>
      </AuthProvider>
    </I18nProvider>
  )
}
