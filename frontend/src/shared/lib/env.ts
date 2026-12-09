/**
 * Lê uma variável de configuração do frontend.
 *
 * Ordem de leitura:
 * 1. window.__ENV__ (Runtime_Env, gerado por docker/env.sh em /env-config.js). É a única
 *    fonte em produção.
 * 2. import.meta.env[key], somente quando import.meta.env.DEV é verdadeiro (vite dev e
 *    testes com Vitest). Em build de produção o ramo some e nenhum valor é embutido.
 *
 * O build de produção usa `envPrefix` neutro (vite.config.ts), então nenhuma variável
 * VITE_* do ambiente ou do `.env` entra no bundle. `npm run verify:bundle-env` confere isso.
 *
 * ## Segurança
 *
 * O arquivo `docker/env.sh` usa uma **whitelist explícita** para prevenir
 * exposição acidental de variáveis sensíveis. Apenas as seguintes variáveis
 * são exportadas para `window.__ENV__`:
 *
 * - VITE_API_BASE_URL (necessária para requisições)
 * - VITE_FIREBASE_* (6 vars - públicas por design, protegidas por Firebase rules)
 * - VITE_EMAIL_VERIFICATION_RESEND_COOLDOWN (config de UX segura)
 *
 * Os valores do Runtime_Env são públicos para qualquer visitante. Nenhum segredo
 * pode usar o prefixo `VITE_`.
 *
 * Para adicionar uma nova variável pública, ela deve ser:
 * 1. Adicionada à whitelist em `docker/env.sh`
 * 2. Documentada aqui
 * 3. Revisada quanto a riscos de segurança
 */

interface RuntimeEnv {
  [key: string]: string | undefined;
}

declare global {
  interface Window {
    __ENV__?: RuntimeEnv;
  }
}

export function getEnv(key: string): string | undefined {
  // 1. Runtime (Docker container)
  if (typeof window !== 'undefined' && window.__ENV__?.[key]) {
    return window.__ENV__[key];
  }

  // 2. Build-time fallback: só em dev e testes
  return import.meta.env.DEV ? (import.meta.env[key] as string | undefined) : undefined;
}
