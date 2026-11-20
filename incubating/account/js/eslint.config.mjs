import { createConfig } from '../../../config/js/eslint.config.mjs';

export default createConfig({
    tsconfigRootDir: import.meta.dirname,
    ignores: ['**/*-types.ts'],
});
