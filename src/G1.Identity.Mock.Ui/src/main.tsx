import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import 'bootstrap/dist/css/bootstrap.min.css';
import './styles/tokens.css';
import { App } from './App';
import { createContinueAuthorization } from './continueAuthorization';
import { loadSelectorMessages } from './localization/selectorMessages';
import { fetchPersonas } from './personas';
import type { LoadPersonas } from './personas';

const loadPersonas: LoadPersonas = import.meta.env.DEV
    ? async () => (await import('./previewPersonas')).previewPersonas
    : fetchPersonas;

const root = document.getElementById('root');
if (!root) {
    throw new Error('No se encontró el contenedor del selector de personas.');
}

const reactRoot = createRoot(root);
try {
    const messages = loadSelectorMessages();
    const onContinueAuthorization = import.meta.env.DEV ? undefined : createContinueAuthorization(root);

    reactRoot.render(
        <StrictMode>
            <App
                messages={messages}
                loadPersonas={loadPersonas}
                preview={import.meta.env.DEV}
                onContinueAuthorization={onContinueAuthorization}
            />
        </StrictMode>,
    );
} catch (error) {
    console.error('No se pudo inicializar el selector de personas.', error);
    reactRoot.render(<p role="alert">No se pudo cargar el selector de personas.</p>);
}
