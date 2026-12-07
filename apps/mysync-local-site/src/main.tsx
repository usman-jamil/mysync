import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { applyTheme, storedTheme } from '@mysync/site-ui';
import '@mysync/site-ui/controls';
import App from './app/app';
import { THEME_STORAGE_KEY } from './app/theme';
import './styles.css';

// Before the first render, so a remembered theme never flashes the other one.
applyTheme(storedTheme(THEME_STORAGE_KEY));

createRoot(document.getElementById('root') as HTMLElement).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
