import { useEffect, useRef, useState } from 'react';
import { PersonaSelector } from './components/PersonaSelector';
import type { SelectorMessages } from './localization/selectorMessages';
import type { LoadPersonas, PersonaOption } from './personas';
import styles from './styles/selector.module.css';

type PersonaListState =
    | { status: 'loading' }
    | { status: 'error' }
    | { status: 'loaded'; personas: readonly PersonaOption[] };

interface AppProps {
    messages: SelectorMessages;
    loadPersonas: LoadPersonas;
    preview?: boolean;
    onContinueAuthorization?: (personaKey: string) => void | Promise<void>;
}

export function App({ messages, loadPersonas, preview = false, onContinueAuthorization }: AppProps) {
    const [list, setList] = useState<PersonaListState>({ status: 'loading' });
    const [attempt, setAttempt] = useState(0);
    const headingRef = useRef<HTMLHeadingElement>(null);

    useEffect(() => {
        const controller = new AbortController();

        async function load() {
            try {
                const personas = await loadPersonas(controller.signal);
                if (!controller.signal.aborted) {
                    setList({ status: 'loaded', personas });
                }
            } catch {
                if (!controller.signal.aborted) {
                    setList({ status: 'error' });
                }
            }
        }

        void load();
        return () => controller.abort();
    }, [loadPersonas, attempt]);

    function handleRetry() {
        headingRef.current?.focus();
        setList({ status: 'loading' });
        setAttempt((previous) => previous + 1);
    }

    const isEmpty = list.status === 'loaded' && list.personas.length === 0;

    return (
        <main className={`container-fluid ${styles.page}`}>
            <div className="row justify-content-center">
                <div className="col-12 col-md-8 col-lg-6 col-xl-5 col-xxl-4">
                    <section className={`card ${styles.panel}`} aria-labelledby="selector-title">
                        <header className={`card-header ${styles.header}`}>
                            <h1 id="selector-title" ref={headingRef} tabIndex={-1}>{messages.heading}</h1>
                        </header>
                        <div className={`card-body ${styles.content}`}>
                            <p className={`alert alert-warning ${styles.notice}`}>
                                {messages.fictionalDataNotice}
                            </p>

                            {preview && <p>{messages.previewNotice}</p>}

                            <div role="status">
                                {list.status === 'loading' && <p>{messages.loadingPersonas}</p>}
                                {isEmpty && <p>{messages.emptyPersonas}</p>}
                            </div>
                            <div role="alert">
                                {list.status === 'error' && (
                                    <p className={`alert alert-danger ${styles.error}`}>
                                        {messages.loadError}
                                    </p>
                                )}
                            </div>

                            {(isEmpty || list.status === 'error') && (
                                <button className={`btn btn-secondary ${styles.secondaryButton}`} type="button" onClick={handleRetry}>
                                    {messages.retryLoad}
                                </button>
                            )}
                            {list.status === 'loaded' && !isEmpty && (
                                <PersonaSelector
                                    messages={messages}
                                    personas={list.personas}
                                    preview={preview}
                                    onContinueAuthorization={onContinueAuthorization}
                                />
                            )}
                        </div>
                    </section>
                </div>
            </div>
        </main>
    );
}
