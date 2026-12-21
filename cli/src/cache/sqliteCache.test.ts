jest.mock('bun:sqlite', () => ({ Database: jest.fn() }), { virtual: true });

import { Database } from 'bun:sqlite';

import { SQLiteCache } from './sqliteCache';

const MockDatabase = Database as unknown as jest.Mock;

describe('SQLiteCache', () => {
    let mockRun: jest.Mock;

    beforeEach(() => {
        mockRun = jest.fn();
        (globalThis as unknown as { Bun?: { sleepSync: jest.Mock } }).Bun = { sleepSync: jest.fn() };
        MockDatabase.mockReset();
        MockDatabase.mockImplementation(() => ({ run: mockRun }));
    });

    afterEach(() => {
        delete (globalThis as { Bun?: unknown }).Bun;
    });

    it('sets busy_timeout before switching the database to WAL', () => {
        new SQLiteCache('cache.sqlite');

        expect(mockRun.mock.calls.map(([sql]) => sql)).toEqual([
            'PRAGMA busy_timeout = 5000',
            'PRAGMA journal_mode = WAL',
            'PRAGMA synchronous = NORMAL',
            'CREATE TABLE IF NOT EXISTS entities (key TEXT PRIMARY KEY, value TEXT)',
            'CREATE TABLE IF NOT EXISTS entities_labels (label TEXT, key TEXT, UNIQUE (label, key))',
        ]);
    });

    it('retries the WAL switch while SQLite reports a busy lock', () => {
        let walAttempts = 0;
        mockRun.mockImplementation((sql: string) => {
            if (sql === 'PRAGMA journal_mode = WAL' && walAttempts++ < 2) {
                throw Object.assign(new Error('database is locked'), {
                    code: walAttempts === 1 ? 'SQLITE_BUSY' : 'SQLITE_BUSY_RECOVERY',
                });
            }
        });

        new SQLiteCache('cache.sqlite');

        expect(mockRun.mock.calls.filter(([sql]) => sql === 'PRAGMA journal_mode = WAL')).toHaveLength(3);
    });
});
