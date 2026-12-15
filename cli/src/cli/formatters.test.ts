import { formatAuthor } from './formatters';

describe('formatAuthor', () => {
    it('prints a verified author', () => {
        expect(formatAuthor({ ok: true, value: 'a@b.c' })).toBe('a@b.c');
    });

    it('prints an anonymous author', () => {
        expect(formatAuthor({ ok: true, value: null })).toBe('anonymous');
    });

    it('prints an unverified author in parentheses', () => {
        expect(formatAuthor({ ok: false, error: { claimedAuthor: 'a@b.c', error: 'bad signature' } })).toBe('(a@b.c)');
    });

    it('prints an unverified anonymous author', () => {
        expect(formatAuthor({ ok: false, error: { claimedAuthor: null, error: 'bad signature' } })).toBe('(anonymous)');
    });

    it('prints an unverified author with no claim as unknown', () => {
        expect(formatAuthor({ ok: false, error: { error: 'bad signature' } })).toBe('(unknown)');
    });
});
