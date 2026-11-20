import { createConfig } from '../config/js/eslint.config.mjs';

export default createConfig({
    tsconfigRootDir: import.meta.dirname,
    ignores: ['**/api/*-types.ts'],
    rules: {
        'no-console': 'off',
    },
});
