import { useActionState, useRef, useState } from 'react';
import type { SelectorMessages } from '../localization/selectorMessages';
import type { PersonaOption } from '../personas';
import styles from '../styles/selector.module.css';

interface PersonaSelectorProps {
    messages: SelectorMessages;
    personas: readonly PersonaOption[];
    preview: boolean;
    onContinueAuthorization?: (personaKey: string) => void | Promise<void>;
}

interface SelectionResult {
    personaKey: string;
    success?: string;
    error?: string;
    continuing?: boolean;
}

export function PersonaSelector({ messages, personas, preview, onContinueAuthorization }: PersonaSelectorProps) {
    const [personaKey, setPersonaKey] = useState('');
    const navigationStarted = useRef(false);
    const [result, submitSelection, isPending] = useActionState(handleSelection, null);
    const isSubmitting = isPending || result?.continuing === true;
    const canContinue = preview || onContinueAuthorization !== undefined;
    const currentResult = result?.personaKey === personaKey ? result : null;

    async function handleSelection(
        previous: SelectionResult | null,
        formData: FormData,
    ): Promise<SelectionResult | null> {
        if (navigationStarted.current) {
            return previous;
        }

        const selected = personas.find((persona) => persona.key === formData.get('persona'));
        if (!selected) {
            return { personaKey, error: messages.invalidSelection };
        }

        if (preview) {
            return {
                personaKey: selected.key,
                success: messages.previewConfirmation.replace('{name}', () => selected.displayName),
            };
        }

        if (!onContinueAuthorization) {
            return null;
        }

        navigationStarted.current = true;
        try {
            await onContinueAuthorization(selected.key);
            return { personaKey: selected.key, continuing: true };
        } catch {
            navigationStarted.current = false;
            return { personaKey: selected.key, error: messages.submissionError };
        }
    }

    return (
        <form
            className={styles.form}
            action={submitSelection}
            onSubmit={(event) => {
                if (isSubmitting || navigationStarted.current) {
                    event.preventDefault();
                }
            }}
        >
            <div>
                <label className={`form-label ${styles.label}`} htmlFor="persona">{messages.personaLabel}</label>
                <select
                    className={`form-select ${styles.select}`}
                    id="persona"
                    name="persona"
                    value={personaKey}
                    onChange={(event) => setPersonaKey(event.currentTarget.value)}
                    aria-describedby="persona-help"
                    required
                >
                    <option value="" disabled>{messages.personaPrompt}</option>
                    {personas.map((persona) => (
                        <option key={persona.key} value={persona.key}>{persona.displayName}</option>
                    ))}
                </select>
            </div>
            <p id="persona-help" className={styles.help}>
                {!canContinue && messages.continuationUnavailable}
                {canContinue && (preview ? messages.previewHelp : messages.authorizationHelp)}
            </p>
            {canContinue && (
                <button
                    className={`btn btn-primary ${styles.primaryButton}`}
                    type="submit"
                    aria-disabled={isSubmitting}
                >
                    {preview ? messages.previewAction : messages.continueAction}
                </button>
            )}
            <div role="status">
                {isSubmitting && <p>{messages.submittingSelection}</p>}
                {!isSubmitting && currentResult?.success && <p>{currentResult.success}</p>}
            </div>
            <div role="alert">
                {!isSubmitting && currentResult?.error && (
                    <p className={`alert alert-danger ${styles.error}`}>{currentResult.error}</p>
                )}
            </div>
        </form>
    );
}
