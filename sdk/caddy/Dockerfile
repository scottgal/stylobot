# syntax=docker/dockerfile:1

# Stage 1: build Caddy with the stylobot module
FROM caddy:2.11.9-builder AS builder

ARG MODULE_VERSION
ENV GOTOOLCHAIN=go1.26.12

RUN test -n "${MODULE_VERSION}" && xcaddy build v2.11.9 \
    --with "github.com/scottgal/caddy-stylobot@${MODULE_VERSION}"

# Stage 2: minimal runtime image
FROM caddy:2.11.9

COPY --from=builder /usr/bin/caddy /usr/bin/caddy

# Verify the module is compiled in
RUN caddy list-modules | grep stylobot

EXPOSE 80 443 2019

CMD ["caddy", "run", "--config", "/etc/caddy/Caddyfile", "--adapter", "caddyfile"]
