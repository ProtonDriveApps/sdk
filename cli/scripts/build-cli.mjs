#!/usr/bin/env bun

import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';

const GIT_ROOT = path.resolve(import.meta.dir, '../..');

// `bun run` puts every ancestor `node_modules/.bin` on PATH, so a stray `bun`
// package (e.g. in the home directory) can silently run the build instead.
const requiredBunVersion = (await Bun.file(path.join(import.meta.dir, '../package.json')).json()).engines.bun;
if (!Bun.semver.satisfies(Bun.version, requiredBunVersion)) {
    const strayPackage = process.execPath.match(/^(.*)\/node_modules\/bun\//)?.[1];
    console.error(
        [
            `Bun ${requiredBunVersion} is required, but ${Bun.version} is running (${process.execPath}).`,
            strayPackage
                ? `It comes from a \`bun\` npm package in ${strayPackage}: \`bun run\` puts every ancestor ` +
                  `\`node_modules/.bin\` on PATH, so it takes precedence over your installed Bun. ` +
                  `Remove it (\`cd ${strayPackage} && bun remove bun\`) and retry.`
                : `Install Bun ${requiredBunVersion} (https://bun.com/docs/installation) and retry.`,
        ].join('\n'),
    );
    process.exit(1);
}

// Print the versions a build would embed, as shell assignments, and exit. A build from a copy without
// git history (the CI reproducibility check) sets them from this output.
if (process.argv.includes('--print-versions')) {
    console.log(`CLI_VERSION=${getVersion('cli')}\nJS_VERSION=${getVersion('js')}`);
    process.exit(0);
}

let target = 'bun';
let entry = 'src/proton-drive.ts';

// Bundle only mode: build without the embedded Bun.
const bundleOnly = process.argv.includes('--bundle-only');
const argv = process.argv.filter(arg => arg !== '--bundle-only');

const arg2 = argv[2];
const arg3 = argv[3];

if (arg2?.endsWith('.ts') && arg3) {
    entry = arg2;
    target = arg3;
} else if (arg2?.endsWith('.ts')) {
    entry = arg2;
} else if (arg2) {
    target = arg2;
}

let outfileArchitecture = '';
if (target.startsWith('bun-')) {
    outfileArchitecture = '/' + target.slice(4);
}

const entryName = path.basename(entry).replace('.ts', '');
const outputDirectory = process.env.CLI_OUTPUT_DIR || `release${outfileArchitecture}`;
const outfile = `${outputDirectory}/${entryName}${bundleOnly ? '.js' : ''}`;

const args = [
    'build',
    ...(bundleOnly ? [] : [
        '--compile',
        // Slower compile, bigger bundle size, faster execution.
        '--bytecode',
    ]),
    `--target=${target}`,
    // Use modern ESM format to allow await syntax in the entry file.
    '--format=esm',
    // Reduce bundle size (not much, the biggest part is the embedded Bun itself).
    '--minify',
    // Include source maps for readable stack traces.
    '--sourcemap=inline',
    '--define',
    `APP_VERSION=${JSON.stringify(`${process.env.CLI_APP_VERSION_NAME || 'external-drive-sdkclijs'}@${getVersion('cli')}`)}`,
    '--define',
    `SDK_VERSION=${JSON.stringify(`js@${getVersion('js')}`)}`,
    '--define',
    `SENTRY_DSN=${JSON.stringify(process.env.SENTRY_DSN)}`,
    entry,
    `--outfile=${outfile}`,
];

// Use the checked Bun, not whichever `bun` comes first on PATH.
const proc = Bun.spawn([process.execPath, ...args], {
    stdio: ['inherit', 'inherit', 'inherit'],
    env: { ...process.env, NODE_ENV: 'production' },
});
const code = await proc.exited;
if (code !== 0) {
    process.exit(code);
}

/**
 * Returns the version to embed for `kind` (`cli` or `js`). It depends only on the commit and, in
 * release pipelines, on RELEASE_TAG, never on which tags the checkout has: a tag pushed between two
 * builds of the same commit must not change what they embed (internal/ci/SPEC.md INT-2).
 * - CLI_VERSION or JS_VERSION, when set (a rebuild takes the versions its producer embedded);
 * - in a release of `kind` (RELEASE_TAG `<kind>/v<version>`), that version;
 * - otherwise (merge requests, `master`, nightly, releases of another kind), the latest release of
 *   `kind` in its CHANGELOG.md, which each release updates. The SDK version is sent to the API
 *   (`x-pm-drive-sdk-version`), which may enforce a minimum, so it must stay a real version.
 * All but the first are followed by `+<commit>`.
 */
function getVersion(kind) {
    const envName = { cli: 'CLI_VERSION', js: 'JS_VERSION' }[kind];
    const envVersion = process.env[envName]?.trim();
    if (envVersion) {
        return envVersion;
    }
    let commit;
    try {
        commit = getShortHash();
    } catch (error) {
        throw new Error(`Cannot determine the commit from git; set ${envName} to build without git`, { cause: error });
    }
    return `${baseVersion(kind)}+${commit}`;
}

function baseVersion(kind) {
    const releaseTag = process.env.RELEASE_TAG?.trim();
    if (!releaseTag) {
        return changelogVersion(kind);
    }
    const match = releaseTag.match(/^(cs|js|cli)\/v(\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)$/);
    if (!match) {
        throw new Error(`RELEASE_TAG is not a release tag (cs|js|cli/v<major>.<minor>.<patch>[-<suffix>]): ${releaseTag}`);
    }
    return match[1] === kind ? match[2] : changelogVersion(kind);
}

/**
 * Returns the version of the latest release in the CHANGELOG.md of `kind`: its first
 * `## <kind>/v<version> (<date>)` heading.
 */
function changelogVersion(kind) {
    const file = path.join(GIT_ROOT, { cli: 'cli', js: 'client/js' }[kind], 'CHANGELOG.md');
    const heading = readFileSync(file, 'utf8')
        .split('\n')
        .map(line => line.match(new RegExp(`^## ${kind}/v(\\S+)`)))
        .find(Boolean);
    if (!heading) {
        throw new Error(`No ${kind} release in ${file}`);
    }
    return heading[1];
}

/** The commit's first 8 hex digits, independent of how many objects the clone has (unlike `--short`). */
function getShortHash() {
    return git(['rev-parse', 'HEAD']).slice(0, 8);
}

function git(args) {
    return execFileSync('git', args, {
        encoding: 'utf8',
        cwd: GIT_ROOT,
        stdio: ['pipe', 'pipe', 'pipe'],
    }).trim();
}
