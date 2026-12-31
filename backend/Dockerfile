FROM node:22-alpine AS build
WORKDIR /app
COPY package.json tsconfig.json ./
RUN npm install
COPY signaling-server ./signaling-server
COPY pairing ./pairing
COPY session-manager ./session-manager
COPY tests ./tests
RUN npm run build

FROM node:22-alpine
WORKDIR /app
COPY package.json ./
RUN npm install --omit=dev
COPY --from=build /app/dist ./dist
EXPOSE 8443
CMD ["node", "dist/signaling-server/src/main.js"]
