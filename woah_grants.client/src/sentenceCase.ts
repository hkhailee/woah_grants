import { STATES } from './states';

// Words that should stay upper case. USAspending gives no way to tell these
// from ordinary words in ALL CAPS text, so extend this list as you spot more.
const ACRONYMS = new Set([
    'AI', 'LLM', 'PLC', 'STEM', 'PII', 'SNAP', 'US', 'USA', 'UEI', 'IDC', 'HIV', 'DNA', 'RNA', 'COVID',
    'II', 'III', 'NIR', 'SWIR', 'EMR', 'YIP', 'DURIP',
    // agencies and institutions
    'USDA', 'DOD', 'DOE', 'DOT', 'HHS', 'HUD', 'EPA', 'FEMA', 'NIH', 'NSF', 'NASA', 'NOAA', 'NIFA', 'ARPA',
    'UF', 'IFAS', 'WSU', 'TSUS', 'NYC',
    // state abbreviations (skipping ones that are also common words: IN, OR, ME, HI, OK, ID)
    ...STATES.map(s => s.code).filter(c => !['IN', 'OR', 'ME', 'HI', 'OK', 'ID'].includes(c)),
]);

// Proper nouns to capitalize, matched against the lower-cased text.
const PROPER_NOUNS = [...STATES.map(s => s.name), 'United States']
    .map(name => ({ pattern: new RegExp(`\\b${name.toLowerCase()}\\b`, 'g'), name }));

const ENTITIES: Record<string, string> = {
    amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", times: '×', nbsp: ' ',
};

// USAspending descriptions come back HTML-escaped (e.g. &#39; and &amp;).
function decodeEntities(text: string): string {
    return text.replace(/&(#x[0-9a-f]+|#\d+|[a-z]+);/gi, (match, entity: string) => {
        if (entity.startsWith('#')) {
            const isHex = entity[1].toLowerCase() === 'x';
            return String.fromCodePoint(parseInt(entity.slice(isHex ? 2 : 1), isHex ? 16 : 10));
        }
        return ENTITIES[entity.toLowerCase()] ?? match;
    });
}

// USAspending descriptions are often ALL CAPS; convert those to sentence case.
// Text that already has lowercase letters is left alone.
export function toSentenceCase(text: string | null): string {
    if (!text) {
        return '';
    }
    if (text !== text.toUpperCase()) {
        return decodeEntities(text);
    }

    let result = decodeEntities(text.toLowerCase())
        // dotted abbreviations such as u.s.
        .replace(/\b(?:[a-z]\.){2,}/g, match => match.toUpperCase())
        // short bracketed words are almost always acronyms, e.g. (snap)
        .replace(/\(([a-z]{2,8})\)/g, (_, word: string) => `(${word.toUpperCase()})`)
        .replace(/\b4-h\b/g, '4-H')
        // words: keep acronyms, and identifiers that mix letters and digits (e.g. 4-h, kab9ebk)
        .replace(/[a-z0-9]+/g, word => {
            const upper = word.toUpperCase();
            const isIdentifier = /[a-z]/.test(word) && /\d/.test(word) && !/^\d+(st|nd|rd|th)$/.test(word);
            return ACRONYMS.has(upper) || isIdentifier ? upper : word;
        });

    for (const { pattern, name } of PROPER_NOUNS) {
        result = result.replace(pattern, name);
    }

    return result
        // first letter of the text, even if it starts with a bracket or quote
        .replace(/^[^A-Za-z]*[a-z]/, match => match.toUpperCase())
        // first letter of each following sentence (but not after a single-letter abbreviation)
        .replace(/(?<!\b[a-z])([.!?]\s+)([a-z])/g, (_, prefix: string, letter: string) => prefix + letter.toUpperCase());
}
