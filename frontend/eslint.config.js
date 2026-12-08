// frontend/eslint.config.js
//
// Проверки фронтенда: синтаксис и типы через typescript-eslint, правила хуков
// React и запрет отладочных вставок. Форматирование не проверяется — его
// держит ревью, а не линтер.

import js from '@eslint/js';
import globals from 'globals';
import tseslint from 'typescript-eslint';
import reactHooks from 'eslint-plugin-react-hooks';
import reactRefresh from 'eslint-plugin-react-refresh';

export default tseslint.config(
  { ignores: ['dist', 'node_modules'] },
  {
    files: ['**/*.{ts,tsx}'],
    extends: [js.configs.recommended, ...tseslint.configs.recommended],
    languageOptions: {
      ecmaVersion: 2022,
      globals: globals.browser,
    },
    plugins: {
      'react-hooks': reactHooks,
      'react-refresh': reactRefresh,
    },
    rules: {
      ...reactHooks.configs.recommended.rules,
      // Загрузка данных в эффекте по параметрам — единственный способ без
      // внешнего стора: состояние «загрузка/ошибка/данные» ставится из эффекта.
      // Остальные правила хуков остаются включёнными.
      'react-hooks/set-state-in-effect': 'off',
      'react-refresh/only-export-components': ['warn', { allowConstantExport: true }],
      'no-console': ['error', { allow: ['error'] }],
      '@typescript-eslint/no-explicit-any': 'error',
      '@typescript-eslint/consistent-type-imports': ['warn', { prefer: 'type-imports' }],
      eqeqeq: ['error', 'smart'],
    },
  },
  {
    // Конфигурация Vite исполняется в Node.
    files: ['vite.config.ts'],
    languageOptions: {
      globals: globals.node,
    },
  }
);
