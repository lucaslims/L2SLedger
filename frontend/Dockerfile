# syntax=docker/dockerfile:1

# Versão da base declarada uma vez, para os três stages usarem a mesma imagem.
ARG NODE_IMAGE=node:24-alpine3.25

# ── Stage 1: Dependencies ───────────────────────────────────────
FROM ${NODE_IMAGE} AS deps
WORKDIR /app

COPY package.json package-lock.json ./
RUN --mount=type=cache,target=/root/.npm \
    npm ci --ignore-scripts

# ── Stage 2: Build ──────────────────────────────────────────────
# Parte de deps diretamente, sem copiar node_modules para uma nova camada.
FROM deps AS build
COPY . .

# No VITE_* ARG or ENV here: values passed at build time end up in the image
# (docker history, layer metadata). Configuration is read at runtime from
# /env-config.js (docker/env.sh). See vite.config.ts (envPrefix in production).
ARG NODE_ENV=production
ENV NODE_ENV=$NODE_ENV

# The bundle check fails the image build if a VITE_* sentinel or an AIza key reaches dist/.
RUN npm run build && npm run verify:bundle-env

# ── Stage 3: Production runtime (serve) ────────────────────────
FROM ${NODE_IMAGE} AS runtime

# OCI image metadata
LABEL org.opencontainers.image.title="L2SLedger Frontend" \
      org.opencontainers.image.description="L2SLedger Frontend SPA (React + Vite)" \
      org.opencontainers.image.source="https://github.com/l2s-ledger/cash-flow" \
      org.opencontainers.image.vendor="L2SLedger"

# apk upgrade aplica as correções de pacotes do sistema (busybox, openssl, musl, zlib)
# que a base ainda não traz. Remover quando a base estiver atualizada.
# npm instala o serve e depois é removido: o npm da base traz tar 7.5.22, sem o fix do tar 8.x.
# O cache montado fica fora da imagem, por isso não há npm cache clean.
RUN --mount=type=cache,target=/root/.npm \
    apk upgrade --no-cache && \
    npm install -g serve@14 && \
    rm -rf /usr/local/lib/node_modules/npm /usr/local/bin/npm /usr/local/bin/npx && \
    addgroup -S appgroup && adduser -S appuser -G appgroup

WORKDIR /app

COPY --from=build --chown=appuser:appgroup /app/dist ./dist

# serve configuration (headers, cache control). Kept outside dist/ so it is not served over HTTP.
COPY --chown=appuser:appgroup docker/env.sh docker/serve.json ./

# Três ajustes em uma camada: fim de linha do env.sh, bit de execução e symlink do env-config.js.
# O symlink aponta para /tmp, que é tmpfs em produção (read_only: true no compose).
RUN sed -i 's/\r$//' ./env.sh && chmod +x ./env.sh && \
    ln -sf /tmp/env-config.js ./dist/env-config.js

# Switch to non-root user
USER appuser

# serve listens on port 3000 by default
EXPOSE 3000

HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
  CMD wget --no-verbose --tries=1 --spider http://localhost:3000/ || exit 1

# env.sh generates env-config.js then exec's the CMD
ENTRYPOINT ["./env.sh"]
CMD ["serve", "./dist", "-l", "3000", "-s", "--symlinks", "--config", "/app/serve.json"]
