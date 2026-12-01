import { useEffect, useState, type CSSProperties } from 'react';
import './App.css';
import { STATES } from './states';
import { toSentenceCase } from './sentenceCase';

interface Grant {
    awardId: string | null;
    recipientName: string | null;
    awardAmount: number | null;
    description: string | null;
    awardingAgency: string | null;
    awardedDate: string | null;
    startDate: string | null;
    endDate: string | null;
    recipientState: string | null;
}

const currency = new Intl.NumberFormat('en-US', {
    style: 'currency',
    currency: 'USD',
    maximumFractionDigits: 0,
});

interface SummaryState {
    loading: boolean;
    text?: string;
    error?: string;
}

// Decorative floating bubbles: size, horizontal position, duration and delay.
const BUBBLES = [
    { '--size': '46px', '--x': '6%',  '--time': '16s', '--delay': '0s' },
    { '--size': '24px', '--x': '18%', '--time': '12s', '--delay': '3s' },
    { '--size': '70px', '--x': '32%', '--time': '20s', '--delay': '6s' },
    { '--size': '30px', '--x': '52%', '--time': '14s', '--delay': '1s' },
    { '--size': '56px', '--x': '68%', '--time': '18s', '--delay': '8s' },
    { '--size': '20px', '--x': '80%', '--time': '11s', '--delay': '4s' },
    { '--size': '40px', '--x': '92%', '--time': '15s', '--delay': '9s' },
] as unknown as CSSProperties[]; // custom properties (--size etc.) aren't in the CSSProperties type

function App() {
    const [summaries, setSummaries] = useState<Record<string, SummaryState>>({});
    const [state, setState] = useState('');
    const [grants, setGrants] = useState<Grant[]>();
    const [loading, setLoading] = useState(false);
    const [message, setMessage] = useState<string>();
    const [bigFish, setBigFish] = useState<Grant[]>();
    const [bigFishError, setBigFishError] = useState<string>();
    const [bigFishNote, setBigFishNote] = useState<string>();
    const [reloadKey, setReloadKey] = useState(0);
    const [excludeGovernment, setExcludeGovernment] = useState(false);

    // (Re)load the Big Fish when the page opens, when the "hide government" toggle changes, or on "Try again".
    // The page can load before the ASP.NET backend has finished starting (the dev server then answers 502),
    // so server errors and connection failures are retried for a while instead of failing on the first try.
    useEffect(() => {
        let cancelled = false;
        setBigFish(undefined);
        setBigFishError(undefined);
        setBigFishNote(undefined);

        (async () => {
            const maxAttempts = 12;
            for (let attempt = 1; attempt <= maxAttempts; attempt++) {
                try {
                    const response = await fetch(`grants/big-fish?excludeGovernment=${excludeGovernment}`);
                    if (cancelled) {
                        return;
                    }
                    if (response.ok) {
                        setBigFish(await response.json());
                        setBigFishNote(undefined);
                        return;
                    }
                    if (response.status < 500 || attempt === maxAttempts) {
                        setBigFishError(await response.text() || "Could not load the big fish.");
                        return;
                    }
                } catch {
                    if (cancelled) {
                        return;
                    }
                    if (attempt === maxAttempts) {
                        setBigFishError('Could not reach the server.');
                        return;
                    }
                }

                setBigFishNote(`Waiting for the server to start... (try ${attempt} of ${maxAttempts})`);
                await new Promise(resolve => setTimeout(resolve, 1500));
                if (cancelled) {
                    return;
                }
            }
        })();

        return () => { cancelled = true; };
    }, [excludeGovernment, reloadKey]);

    let contents;
    if (loading) {
        contents = <div className="status">
            <span className="orb orb-float" aria-hidden="true" />
            <p>Reading the psychic waves...</p>
        </div>;
    } else if (message) {
        contents = <div className="status"><p>{message}</p></div>;
    } else if (grants) {
        contents = <section className="grant-grid" aria-labelledby="tableLabel">
            {grants.map((grant, i) => renderCard(grant, `state-${grant.awardId}-${i}`))}
        </section>;
    } else {
        contents = <>
            <div className="status">
                <span className="orb orb-float" aria-hidden="true" />
                <p>Pick a state to see its newest grants!</p>
            </div>

            <section className="big-fish" aria-labelledby="bigFishTitle">
                <h2 id="bigFishTitle" className="big-fish-title"><span aria-hidden="true">🐟</span> The Big Fish</h2>
                <p className="big-fish-sub">The 10 biggest brand-new grants awarded nationwide in the last 9 months</p>
                <label className="switch">
                    <input
                        type="checkbox"
                        checked={excludeGovernment}
                        onChange={e => setExcludeGovernment(e.target.checked)} />
                    <span className="switch-track" aria-hidden="true" />
                    Hide government agencies
                </label>
                {bigFishError
                    ? <div className="status">
                        <p>{bigFishError}</p>
                        <button className="summarize-btn" onClick={() => setReloadKey(k => k + 1)}>Try again</button>
                    </div>
                    : bigFish === undefined
                        ? <p className="big-fish-sub">{bigFishNote ?? 'Reeling in the big fish...'}</p>
                        : <div className="grant-grid">
                            {bigFish.map((grant, i) => renderCard(grant, `fish-${grant.awardId}-${i}`, i + 1))}
                        </div>}
            </section>
        </>;
    }

    return (
        <div className="app">
            <div className="bubbles" aria-hidden="true">
                {BUBBLES.map((style, i) => <span key={i} style={style} />)}
            </div>
            <header className="hero">
                <h1 id="tableLabel">Grants Around the States</h1>
                <p className="hero-sub">This project creates a interactive map of grants and the companies they were awarded to.</p>
            </header>

            <div className="orb-divider" aria-hidden="true"><span className="orb" /></div>

            <div className="picker">
                <label htmlFor="stateSelect">Choose your state</label>
                <select id="stateSelect" value={state} onChange={e => selectState(e.target.value)}>
                    <option value="">-- Select a state --</option>
                    {STATES.map(s => <option key={s.code} value={s.code}>{s.name}</option>)}
                </select>
            </div>

            {contents}
        </div>
    );

    function renderCard(grant: Grant, key: string, rank?: number) {
        const summary = summaries[key];
        return <article className="grant-card" key={key}>
            <header className="card-header">
                <h2 className="card-name">{grant.recipientName}</h2>
                {grant.awardAmount !== null && <div className="card-amount">
                    <small>AWARD</small>
                    {currency.format(grant.awardAmount)}
                </div>}
            </header>

            <div className="card-tags">
                {rank !== undefined && <span className="chip chip-rank"><span aria-hidden="true">🐟</span> #{rank}</span>}
                {grant.recipientState && <span className="chip chip-state">{grant.recipientState}</span>}
                {grant.awardingAgency && <span className="chip">{grant.awardingAgency}</span>}
                {grant.awardId && <span className="chip chip-id">#{grant.awardId}</span>}
            </div>

            <dl className="card-stats">
                <div><dt>Awarded</dt><dd>{grant.awardedDate ?? '—'}</dd></div>
                <div><dt>Start</dt><dd>{grant.startDate ?? '—'}</dd></div>
                <div><dt>End</dt><dd>{grant.endDate ?? '—'}</dd></div>
            </dl>

            {summary?.text
                ? <div className="summary-expand">
                    <p className="grant-summary"><strong>Summary:</strong> {summary.text}</p>
                </div>
                : <p className="summarize-row">
                    <button
                        className="summarize-btn"
                        onClick={() => summarize(grant, key)}
                        disabled={summary?.loading}>
                        {summary?.loading
                            ? <><span className="summarize-spinner" aria-hidden="true" /> Summarizing...</>
                            : <><span aria-hidden="true">✨</span> Summarize</>}
                    </button>
                    {summary?.error && <span className="summary-error"> {summary.error}</span>}
                </p>}

            <div className="grant-description" tabIndex={0} role="region" aria-label="Grant description">
                <strong>Description:</strong> {toSentenceCase(grant.description)}
            </div>
        </article>;
    }

    async function summarize(grant: Grant, key: string) {
        setSummaries(prev => ({ ...prev, [key]: { loading: true } }));
        try {
            const response = await fetch('grants/summarize', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    description: grant.description,
                    amount: grant.awardAmount,
                    startDate: grant.startDate,
                    endDate: grant.endDate,
                }),
            });
            if (response.ok) {
                const data: { summary: string } = await response.json();
                setSummaries(prev => ({ ...prev, [key]: { loading: false, text: data.summary } }));
            } else {
                const error = await response.text() || "Could not summarize this grant.";
                setSummaries(prev => ({ ...prev, [key]: { loading: false, error } }));
            }
        } catch {
            setSummaries(prev => ({ ...prev, [key]: { loading: false, error: 'Could not reach the server.' } }));
        }
    }

    async function selectState(code: string) {
        setSummaries(prev => Object.fromEntries(Object.entries(prev).filter(([key]) => key.startsWith('fish-'))));
        setState(code);
        setGrants(undefined);
        setMessage(undefined);
        if (!code) {
            return;
        }

        setLoading(true);
        try {
            const response = await fetch(`grants/latest?state=${code}`);
            if (response.ok) {
                setGrants(await response.json());
            } else if (response.status === 404) {
                setMessage('No grants found for that state.');
            } else {
                setMessage(await response.text() || "Could not load grants.");
            }
        } catch {
            setMessage('Could not reach the server.');
        } finally {
            setLoading(false);
        }
    }
}

export default App;
