import selectorMessagesXml from './SelectorMessages.resx?raw';

const requiredKeys = [
    'heading',
    'fictionalDataNotice',
    'previewNotice',
    'loadingPersonas',
    'emptyPersonas',
    'loadError',
    'retryLoad',
    'invalidSelection',
    'previewConfirmation',
    'submissionError',
    'personaLabel',
    'personaPrompt',
    'continuationUnavailable',
    'previewHelp',
    'authorizationHelp',
    'previewAction',
    'continueAction',
    'submittingSelection',
] as const;

export type SelectorMessages = Readonly<Record<typeof requiredKeys[number], string>>;

export function loadSelectorMessages(): SelectorMessages {
    const catalog = new DOMParser().parseFromString(selectorMessagesXml, 'application/xml');
    const root = catalog.documentElement;
    if (root.tagName !== 'root' || catalog.querySelector('parsererror')) {
        throw new Error('SelectorMessages.resx: XML no válido.');
    }

    const values = new Map<string, string>();
    for (const entry of root.querySelectorAll('data')) {
        const key = entry.getAttribute('name');
        const value = entry.querySelector('value')?.textContent;
        if (!key?.trim()) {
            throw new Error('SelectorMessages.resx: entrada sin clave.');
        }
        if (values.has(key)) {
            throw new Error(`SelectorMessages.resx: clave duplicada «${key}».`);
        }
        if (!value?.trim()) {
            throw new Error(`SelectorMessages.resx: valor vacío para «${key}».`);
        }
        values.set(key, value);
    }

    const entries = requiredKeys.map((key) => {
        const value = values.get(key);
        if (value === undefined) {
            throw new Error(`SelectorMessages.resx: falta la clave «${key}».`);
        }
        return [key, value] as const;
    });
    const messages = Object.fromEntries(entries) as SelectorMessages;
    if (!messages.previewConfirmation.includes('{name}')) {
        throw new Error('SelectorMessages.resx: «previewConfirmation» requiere el marcador {name}.');
    }
    return messages;
}
