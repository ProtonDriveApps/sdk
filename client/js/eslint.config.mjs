import { createConfig } from '../../config/js/eslint.config.mjs';

export default createConfig({
    tsconfigRootDir: import.meta.dirname,
    ignores: ['**/apiService/*Types.ts', 'src/search/vendor/**'],
    rules: {
        'no-restricted-properties': [
            'error',
            {
                object: 'CryptoProxy',
                message: '`CryptoProxy` is not meant to be used in the SDK. Use `OpenPGPCryptoWithCryptoProxy` instead.',
            },
        ],
    },
});
