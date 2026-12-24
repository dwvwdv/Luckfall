FROM node:22-alpine AS build
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY tsconfig.json ./
COPY src ./src
RUN npm run build

FROM heroiclabs/nakama:3.43.1
COPY --from=build /src/build/main.js /nakama/data/modules/main.js
COPY start.sh /nakama/start.sh
ENTRYPOINT ["/usr/bin/tini", "--", "/bin/sh", "/nakama/start.sh"]
