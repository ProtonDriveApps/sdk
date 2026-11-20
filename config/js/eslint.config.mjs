import { createRequire } from 'node:module';
import path from 'node:path';

const baseRules = {
    'simple-import-sort/imports': [
        'error',
        {
            groups: [
                ['^\u0000'],
                ['^node:', '^bun:'],
                ['^(?!@protontech/)@?\\w'],
                ['^@protontech/'],
                ['^proton-drive'],
                ['^\\.'],
            ],
        },
    ],
    'simple-import-sort/exports': 'error',
    'comma-spacing': ['error', { before: false, after: true }],
    'tsdoc/syntax': 'warn',
    'no-console': 'error',
    '@typescript-eslint/no-floating-promises': 'error',
    '@typescript-eslint/consistent-type-exports': 'error',
    '@typescript-eslint/no-explicit-any': 'error',
};

/**
 * Shared flat ESLint config for the JS packages.
 *
 * Plugins are resolved from the calling package (`tsconfigRootDir`), because
 * each package has its own `node_modules` and this folder has none.
 */
export function createConfig({ tsconfigRootDir, rules = {}, ignores = [] }) {
    const require = createRequire(path.join(tsconfigRootDir, 'package.json'));
    const tsPlugin = require('@typescript-eslint/eslint-plugin');
    const tsParser = require('@typescript-eslint/parser');
    const tsdoc = require('eslint-plugin-tsdoc');
    const simpleImportSort = require('eslint-plugin-simple-import-sort');

    return [
        {
            // Only TypeScript is linted, as `--ext .ts` did with eslintrc.
            ignores: ['**/node_modules/**', '**/dist/**', '**/*.js', '**/*.mjs', '**/*.cjs', ...ignores],
        },
        ...tsPlugin.configs['flat/recommended'],
        {
            files: ['**/*.ts'],
            languageOptions: {
                parser: tsParser,
                parserOptions: {
                    tsconfigRootDir,
                    project: './tsconfig.json',
                    sourceType: 'module',
                },
            },
            plugins: {
                '@typescript-eslint': tsPlugin,
                tsdoc,
                'simple-import-sort': simpleImportSort,
            },
            rules: {
                ...baseRules,
                ...rules,
            },
        },
        {
            files: ['**/*.test.ts'],
            rules: {
                '@typescript-eslint/no-explicit-any': 'off',
                '@typescript-eslint/no-unused-vars': 'off',
            },
        },
    ];
}
