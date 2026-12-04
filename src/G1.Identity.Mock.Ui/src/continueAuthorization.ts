const selectorPath = '/identity/select-persona';
const requestUriPattern = /^urn:ietf:params:oauth:request_uri:[A-Za-z0-9_-]{1,256}$/;

export function createContinueAuthorization(root: HTMLElement): ((personaKey: string) => void) | undefined {
    const { requestUri, clientId, antiforgery } = root.dataset;
    if (window.location.pathname !== selectorPath
        || !requestUri || requestUri !== requestUri.trim() || !requestUriPattern.test(requestUri)
        || !clientId?.trim() || clientId.length > 256
        || !antiforgery?.trim()) {
        return undefined;
    }

    return (personaKey) => {
        const form = document.createElement('form');
        form.method = 'post';
        form.action = new URL(selectorPath, window.location.origin).href;
        form.hidden = true;

        const fields = { requestUri, clientId, personaKey, __RequestVerificationToken: antiforgery };
        for (const [name, value] of Object.entries(fields)) {
            const input = document.createElement('input');
            input.type = 'hidden';
            input.name = name;
            input.value = value;
            form.append(input);
        }

        document.body.append(form);
        try {
            form.submit();
        } catch (error) {
            form.remove();
            throw error;
        }
    };
}
