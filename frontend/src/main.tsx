import '@fontsource-variable/inter'
import '@fontsource-variable/noto-sans-bengali'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import App from './App'
import { BranchProvider } from './context/BranchContext'
import { ToastProvider } from './context/ToastContext'
import './styles/app.css'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <BrowserRouter>
      <ToastProvider>
        <BranchProvider>
          <App />
        </BranchProvider>
      </ToastProvider>
    </BrowserRouter>
  </StrictMode>,
)
