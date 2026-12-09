# ── Stage 1: Dependencies ───────────────────────────────────────
FROM node:25-alpine AS deps
WORKDIR /app

COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts

# ── Stage 2: Build ──────────────────────────────────────────────
FROM node:25-alpine AS build
WORKDIR /app

COPY --from=deps /app/node_modules ./node_modules
COPY . .

# No VITE_* ARG or ENV here: values passed at build time end up in the image
# (docker history, layer metadata). Configuration is read at runtime from
# /env-config.js (docker/env.sh). See vite.config.ts (envPrefix in production).
ARG NODE_ENV=production
ENV NODE_ENV=$NODE_ENV

# The bundle check fails the image build if a VITE_* sentinel or an AIza key reaches dist/.
RUN npm run build && npm run verify:bundle-env

# ── Stage 3: Production runtime (serve) ────────────────────────
FROM node:25-alpine AS runtime

# OCI image metadata
LABEL org.opencontainers.image.title="L2SLedger Frontend" \
      org.opencontainers.image.description="L2SLedger Frontend SPA (React + Vite)" \
      org.opencontainers.image.source="https://github.com/l2s-ledger/cash-flow" \
      org.opencontainers.image.vendor="L2SLedger"

# Install serve — lightweight static file server with SPA support (~2MB)
# No devDependencies, no build tools, minimal attack surface
# npm is only needed to install serve. The npm bundled in node:24-alpine ships tar 7.5.22,
# and its ^7.5.22 range cannot reach the tar 8.x fixes, so npm is removed from the runtime image.
RUN npm install -g serve@14 && \
    npm cache clean --force && \
    rm -rf /usr/local/lib/node_modules/npm /usr/local/bin/npm /usr/local/bin/npx

# Security: create non-root user
RUN addgroup -S appgroup && adduser -S appuser -G appgroup

WORKDIR /app

# Copy only the built static assets — no node_modules, no source code
COPY --from=build --chown=appuser:appgroup /app/dist ./dist

# Symlink env-config.js to /tmp so env.sh can write it on read-only filesystems
# /tmp is mounted as tmpfs in production (docker-compose read_only: true)
RUN ln -sf /tmp/env-config.js ./dist/env-config.js

# Copy env.sh entrypoint script for runtime VITE_* injection
COPY --chown=appuser:appgroup docker/env.sh ./env.sh
RUN sed -i 's/\r$//' ./env.sh && chmod +x ./env.sh

# serve configuration (headers, cache control). Kept outside dist/ so it is not served over HTTP.
COPY --chown=appuser:appgroup docker/serve.json ./serve.json

# Switch to non-root user
USER appuser

# serve listens on port 3000 by default
EXPOSE 3000

HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
  CMD wget --no-verbose --tries=1 --spider http://localhost:3000/ || exit 1

# env.sh generates env-config.js then exec's the CMD
ENTRYPOINT ["./env.sh"]
CMD ["serve", "./dist", "-l", "3000", "-s", "--symlinks", "--config", "/app/serve.json"]
