# Configuração de Runtime Pública

> Declara o que é público na configuração do frontend: o arquivo `/env-config.js`, a whitelist do `env.sh` e a regra sobre o prefixo `VITE_`.
> Este documento não contém valores reais. Os exemplos usam nomes de variáveis e placeholders.

---

## 1. O que é público

O container do frontend gera `/env-config.js` ao iniciar, pelo script [`docker/env.sh`](../../frontend/docker/env.sh). O `index.html` carrega esse arquivo antes da aplicação:

```html
<script src="/env-config.js"></script>
```

Por isso:

- Todo o conteúdo de `/env-config.js` é público. Qualquer visitante lê o arquivo pelo navegador ou com `curl`.
- Nenhum segredo pode ser escrito nesse arquivo.
- Nenhum segredo pode usar o prefixo `VITE_`. Em modo de desenvolvimento, o Vite também entrega variáveis `VITE_*` ao navegador, então o prefixo não separa valores públicos de valores sensíveis.

Os segredos ficam em dois lugares:

- No ambiente do backend, sem prefixo `VITE_`. Exemplos: `POSTGRES_PASSWORD` e o arquivo de credencial do Firebase, que fica fora do repositório.
- Nas restrições do console do Firebase, para a Web API Key, que é um identificador público. O procedimento está em [Ações manuais de segurança, seção 2](manual-security-actions.md#2-restringir-a-firebase-web-api-key).

---

## 2. Whitelist do `env.sh`

A whitelist está na variável `ALLOWED_VARS` de [`frontend/docker/env.sh`](../../frontend/docker/env.sh). Somente essas oito variáveis são escritas em `window.__ENV__`. Uma variável só entra no arquivo se estiver definida e não vazia.

| Variável | Lida em |
|----------|---------|
| `VITE_API_BASE_URL` | [`frontend/src/shared/lib/api/client.ts`](../../frontend/src/shared/lib/api/client.ts) |
| `VITE_FIREBASE_API_KEY` | [`frontend/src/shared/lib/firebase/config.ts`](../../frontend/src/shared/lib/firebase/config.ts) |
| `VITE_FIREBASE_AUTH_DOMAIN` | `frontend/src/shared/lib/firebase/config.ts` |
| `VITE_FIREBASE_PROJECT_ID` | `frontend/src/shared/lib/firebase/config.ts` |
| `VITE_FIREBASE_STORAGE_BUCKET` | `frontend/src/shared/lib/firebase/config.ts` |
| `VITE_FIREBASE_MESSAGING_SENDER_ID` | `frontend/src/shared/lib/firebase/config.ts` |
| `VITE_FIREBASE_APP_ID` | `frontend/src/shared/lib/firebase/config.ts` |
| `VITE_EMAIL_VERIFICATION_RESEND_COOLDOWN` | [`VerifyEmailCard.tsx`](../../frontend/src/features/auth/components/VerifyEmailCard.tsx). Sem valor, o cooldown é 60 segundos. |

Variáveis fora da lista não entram em `/env-config.js`. Isso vale para qualquer variável do container, incluindo as que não têm prefixo `VITE_`, como `DB_PASSWORD`.

Para incluir uma variável nova na whitelist:

1. Confirme que o valor é público. Qualquer visitante poderá lê-lo.
2. Adicione o nome em `ALLOWED_VARS` do `env.sh`.
3. Inclua uma linha nesta tabela e atualize a descrição de [`env.ts`](../../frontend/src/shared/lib/env.ts).

---

## 3. Como o valor chega ao navegador

1. **Compose.** Os serviços `frontend` de [`docker-compose.yml`](../../docker-compose.yml) e de [`docker-compose.prod.yml`](../../docker-compose.prod.yml) repassam ao container `VITE_API_BASE_URL` e as seis variáveis `VITE_FIREBASE_*`, lidas do ambiente do host. Os dois arquivos não repassam `VITE_EMAIL_VERIFICATION_RESEND_COOLDOWN`, então vale o padrão de 60 segundos.
2. **Entrypoint.** O `env.sh` roda como `ENTRYPOINT` do container e gera `/env-config.js` com a whitelist. O arquivo fica em `/tmp`, e `dist/env-config.js` é um link simbólico para ele.
3. **Leitura no código.** `getEnv` em [`env.ts`](../../frontend/src/shared/lib/env.ts) lê `window.__ENV__` primeiro. Lê `import.meta.env` somente quando `import.meta.env.DEV` é verdadeiro, ou seja, no servidor de desenvolvimento e nos testes.
4. **Cache.** A regra de [`frontend/docker/serve.json`](../../frontend/docker/serve.json) envia `Cache-Control: no-store, no-cache, must-revalidate` para `env-config.js`. O navegador busca a configuração atual a cada carregamento.

---

## 4. O bundle de produção não contém valores `VITE_*`

- Em produção, [`frontend/vite.config.ts`](../../frontend/vite.config.ts) define `envPrefix` como `L2S_NO_CLIENT_ENV_`. Com esse prefixo, o Vite não carrega nenhuma variável `VITE_*` em `import.meta.env`. Em desenvolvimento e nos testes, o prefixo continua `VITE_`.
- O [`frontend/Dockerfile`](../../frontend/Dockerfile) não declara `ARG` nem `ENV` com nome `VITE_`. Um `--build-arg VITE_*` não é usado pelo build.
- O script [`frontend/scripts/verify-bundle-env.mjs`](../../frontend/scripts/verify-bundle-env.mjs), exposto como `npm run verify:bundle-env`, faz um build com valores sentinela. Ele falha se um sentinela ou um padrão de chave Google (`AIza` seguido de 35 caracteres) aparecer nos arquivos gerados. O estágio de build do Dockerfile executa esse script, e a imagem não é construída se ele falhar.

---

## 5. Variável removida: `VITE_ENABLE_DEVTOOLS`

`VITE_ENABLE_DEVTOOLS` não era lida por nenhum código de `src/`. Ela foi removida de `frontend/src/vite-env.d.ts`, do `frontend/Dockerfile`, de `docker-compose.yml`, de `docker-compose.prod.yml` e de `frontend/.env.example`. Os devtools do React Query aparecem apenas quando `import.meta.env.DEV` é verdadeiro.

Ainda citam essa variável, e precisam ser atualizados:

- `.env.example` na raiz do repositório.
- [`2-local-development.md`](2-local-development.md), [`3-docker-local.md`](3-docker-local.md) e [`6-environment-variables.md`](6-environment-variables.md).

---

## 6. Nome legado no backend

No [`docker-compose.yml`](../../docker-compose.yml) de desenvolvimento, o serviço do backend recebe `Firebase__WebAPIKey` a partir de `VITE_FIREBASE_API_KEY` do host. O [`docker-compose.prod.yml`](../../docker-compose.prod.yml) usa `FIREBASE_WEB_API_KEY`. O nome `VITE_` no backend de desenvolvimento é um resíduo. Não use o prefixo `VITE_` em nenhuma variável nova, mesmo para o backend.

---

## 7. Como conferir

- Build sem valores sentinela: `npm run verify:bundle-env` dentro de `frontend/`. O comando sai com código 0 quando não encontra sentinela nem padrão `AIza`.
- Após um `npm run build`, procure em `dist/` os valores do seu `frontend/.env`. O resultado deve ser vazio. Não copie os valores para a busca nem para documentação.
- Cabeçalho do arquivo de runtime: `curl -I https://<HOST_PUBLICO>/env-config.js` deve mostrar `Cache-Control: no-store`.

---

## Referências

- [Ações manuais de segurança](manual-security-actions.md): restrição da Firebase Web API Key, revisão do histórico Git e variáveis novas.
- [Variáveis de ambiente](6-environment-variables.md): referência geral das variáveis.
- [`frontend/docker/env.sh`](../../frontend/docker/env.sh): whitelist de origem.
