import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import '@race-intelligence/shared/ui/styles.css';
import { applyStoredTheme } from '@race-intelligence/shared/ui/theme.ts';
import { App } from './App';
import './styles.css';

applyStoredTheme();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
