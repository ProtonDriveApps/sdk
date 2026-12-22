import { type ChildProcess, spawn } from 'node:child_process';
import { mkdtemp, rm } from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { DatabaseSync } from 'node:sqlite';

import { SQLiteCache } from './sqliteCache';

// Jest runs under Node.js, where `bun:sqlite` does not exist. The cache runs on Node.js's own
// SQLite instead, so the tests exercise real SQLite locking between processes.
jest.mock(
    'bun:sqlite',
    () => {
        const nodeSqlite = jest.requireActual<typeof import('node:sqlite')>('node:sqlite');

        class Database {
            static readonly opened: Database[] = [];
            readonly executedStatements: string[] = [];
            private readonly db: InstanceType<typeof nodeSqlite.DatabaseSync>;

            constructor(file: string) {
                this.db = new nodeSqlite.DatabaseSync(file);
                Database.opened.push(this);
            }

            run(sql: string) {
                this.executedStatements.push(sql);
                this.db.exec(sql);
            }

            query(sql: string) {
                return this.db.prepare(sql);
            }

            close() {
                this.db.close();
            }
        }

        return { Database };
    },
    { virtual: true },
);

type FakeDatabase = {
    executedStatements: string[];
    query(sql: string): { get(): unknown };
    close(): void;
};

const { Database: FakeDatabaseClass } = jest.requireMock<{ Database: { opened: FakeDatabase[] } }>('bun:sqlite');

// Must match SQLITE_BUSY_TIMEOUT_MS in sqliteCache.ts.
const BUSY_TIMEOUT_MS = 5000;

// Runs in a separate process: opens the file, takes an exclusive lock, reports it on stdout,
// keeps it for the given time and releases it.
const LOCK_HOLDER_SCRIPT = `
const { DatabaseSync } = require('node:sqlite');
const db = new DatabaseSync(process.argv[1]);
db.exec('BEGIN EXCLUSIVE');
db.exec('CREATE TABLE IF NOT EXISTS lock_holder (value TEXT)');
process.stdout.write('locked\\n');
Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, Number(process.argv[2]));
db.exec('COMMIT');
db.close();
`;

describe('SQLiteCache', () => {
    let cacheDir: string;
    let cacheFile: string;
    let lockHolder: ChildProcess | undefined;

    beforeEach(async () => {
        cacheDir = await mkdtemp(path.join(os.tmpdir(), 'drive-cli-sqlite-cache-'));
        cacheFile = path.join(cacheDir, 'cache-entities.sqlite');
        lockHolder = undefined;
    });

    afterEach(async () => {
        lockHolder?.kill();
        for (const database of FakeDatabaseClass.opened.splice(0)) {
            try {
                database.close();
            } catch {
                // Already closed by the cache.
            }
        }
        await rm(cacheDir, { recursive: true, force: true });
    });

    it('sets the busy timeout before any other statement', () => {
        // Arrange
        // Nothing to arrange: the cache file does not exist yet.

        // Act
        new SQLiteCache(cacheFile);

        // Assert
        expect(lastOpenedDatabase().executedStatements.slice(0, 3)).toEqual([
            `PRAGMA busy_timeout = ${BUSY_TIMEOUT_MS}`,
            'PRAGMA journal_mode = WAL',
            'PRAGMA synchronous = NORMAL',
        ]);
    });

    it('uses WAL mode with synchronous NORMAL and the busy timeout', () => {
        // Arrange
        new SQLiteCache(cacheFile);
        const database = lastOpenedDatabase();

        // Act
        const pragmas = {
            journalMode: database.query('PRAGMA journal_mode').get(),
            synchronous: database.query('PRAGMA synchronous').get(),
            busyTimeout: database.query('PRAGMA busy_timeout').get(),
        };

        // Assert
        expect(pragmas).toEqual({
            journalMode: { journal_mode: 'wal' },
            // NORMAL is 1.
            synchronous: { synchronous: 1 },
            busyTimeout: { timeout: BUSY_TIMEOUT_MS },
        });
    });

    it('waits for a lock held by another process shorter than the busy timeout', async () => {
        // Arrange
        const lockDurationMs = 1000;
        lockHolder = await holdLock(cacheFile, lockDurationMs);

        // Act
        const { cache, elapsedMs } = measureOpen(cacheFile);

        // Assert
        expect(elapsedMs).toBeGreaterThanOrEqual(lockDurationMs / 2);
        await cache.setEntity('key', 'value');
        await expect(cache.getEntity('key')).resolves.toBe('value');
    });

    it(
        'fails with the SQLite error when another process holds the lock longer than the busy timeout',
        async () => {
            // Arrange
            lockHolder = await holdLock(cacheFile, BUSY_TIMEOUT_MS * 3);

            // Act
            const { error, elapsedMs } = measureFailedOpen(cacheFile);

            // Assert
            expect(String(error)).toContain('database is locked');
            expect(elapsedMs).toBeGreaterThanOrEqual(BUSY_TIMEOUT_MS / 2);
            expect(elapsedMs).toBeLessThan(BUSY_TIMEOUT_MS * 2);
        },
        BUSY_TIMEOUT_MS * 4,
    );

    it('opens a cache file created by the previous version without a migration', async () => {
        // Arrange
        createCacheFileAsVersion090(cacheFile);

        // Act
        const cache = new SQLiteCache(cacheFile);

        // Assert
        await expect(cache.getEntity('existing-key')).resolves.toBe('existing-value');
        const byTag = [];
        for await (const result of cache.iterateEntitiesByTag('existing-tag')) {
            byTag.push(result);
        }
        expect(byTag).toEqual([{ key: 'existing-key', ok: true, value: 'existing-value' }]);
    });
});

function lastOpenedDatabase(): FakeDatabase {
    const database = FakeDatabaseClass.opened.at(-1);
    if (!database) {
        throw new Error('No database was opened');
    }
    return database;
}

function holdLock(file: string, durationMs: number): Promise<ChildProcess> {
    return new Promise((resolve, reject) => {
        const child = spawn(process.execPath, ['-e', LOCK_HOLDER_SCRIPT, file, String(durationMs)], {
            stdio: ['ignore', 'pipe', 'ignore'],
        });
        child.stdout?.once('data', () => resolve(child));
        child.once('error', reject);
        child.once('exit', (code) => reject(new Error(`Lock holder exited early with code ${code}`)));
    });
}

function measureOpen(file: string): { cache: SQLiteCache; elapsedMs: number } {
    const start = Date.now();
    const cache = new SQLiteCache(file);
    return { cache, elapsedMs: Date.now() - start };
}

function measureFailedOpen(file: string): { error: unknown; elapsedMs: number } {
    const start = Date.now();
    try {
        new SQLiteCache(file);
    } catch (error) {
        return { error, elapsedMs: Date.now() - start };
    }
    throw new Error('Opening the cache was expected to fail');
}

// Same statements, in the same order, as SQLiteCache in cli/v0.9.0.
function createCacheFileAsVersion090(file: string) {
    const db = new DatabaseSync(file);
    db.exec('PRAGMA journal_mode = WAL');
    db.exec('PRAGMA synchronous = NORMAL');
    db.exec(`PRAGMA busy_timeout = ${BUSY_TIMEOUT_MS}`);
    db.exec('CREATE TABLE IF NOT EXISTS entities (key TEXT PRIMARY KEY, value TEXT)');
    db.exec('CREATE TABLE IF NOT EXISTS entities_labels (label TEXT, key TEXT, UNIQUE (label, key))');
    db.prepare('INSERT INTO entities (key, value) VALUES ($key, $value)').run({
        $key: 'existing-key',
        $value: 'existing-value',
    });
    db.prepare('INSERT INTO entities_labels (label, key) VALUES ($label, $key)').run({
        $label: 'existing-tag',
        $key: 'existing-key',
    });
    db.close();
}
