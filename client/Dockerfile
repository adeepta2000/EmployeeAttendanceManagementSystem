# syntax=docker/dockerfile:1
# The Nordwin Attendance web client and BFF (spec §2.8). Build from client/:
#   docker build -t nordwin-attendance-client client
# API_BASE_URL is read at run time, so one image works against any API.

ARG NODE_VERSION=24

# ---- deps: install exactly what package-lock.json says ----
FROM node:${NODE_VERSION}-bookworm-slim AS deps
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund

# ---- build: a standalone production build (next.config.ts reads NEXT_OUTPUT) ----
FROM node:${NODE_VERSION}-bookworm-slim AS build
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1 \
    NEXT_OUTPUT=standalone
COPY --from=deps /app/node_modules ./node_modules
COPY . .
# The app has no static files yet, so client/public doesn't exist; create it, or the final stage's COPY of
# /app/public fails ("not found"). Files added there later are copied as usual.
RUN mkdir -p public && npm run build

# ---- final: node and the traced server only, running as the image's non-root "node" user ----
FROM node:${NODE_VERSION}-bookworm-slim AS final
WORKDIR /app
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    HOSTNAME=0.0.0.0 \
    PORT=3000

COPY --from=build --chown=root:root /app/public ./public
COPY --from=build --chown=root:root /app/.next/standalone ./
COPY --from=build --chown=root:root /app/.next/static ./.next/static

# Next.js writes its runtime cache under .next/cache; that is the only path the node user may write.
RUN mkdir -p .next/cache && chown node:node .next/cache

USER node
EXPOSE 3000

HEALTHCHECK --interval=15s --timeout=6s --start-period=20s --retries=5 \
    CMD ["node", "-e", "fetch('http://127.0.0.1:3000/login',{redirect:'manual'}).then(r=>{process.exitCode=r.status===200?0:1},()=>{process.exitCode=1})"]

CMD ["node", "server.js"]
