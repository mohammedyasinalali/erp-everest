# Everest web — the React app built and served by Caddy, which also proxies /api to the API
# and gets HTTPS certificates automatically. Caddy's config is mounted from deploy/Caddyfile.

FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npm run build

FROM caddy:2.10-alpine
COPY --from=build /app/dist /srv
