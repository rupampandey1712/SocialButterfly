# Nginx edge for SocialMediaWeb

The running Docker stack uses Nginx **1.30.6** as its public entry point. The application URL is unchanged: **https://localhost:8443**. HTTP on port 8080 redirects to HTTPS with status 308.

```text
Browser → Nginx :8443
             ├─ /assets/* → compiled React assets
             └─ pages, API and media → Kestrel :8080 (private)
                                          └─ SQL / Redis / Chroma / queues
```

Nginx serves assets directly. ASP.NET supplies the HTML shell and API responses, retaining direct-URL admin authorization and the dynamic page/API CSP. Database, ownership, role, CSRF, password and per-user quota checks remain in the application. Redis continues to cache RAG data; Nginx has **no shared proxy cache** for authenticated responses.

## Ownership and defaults

| Responsibility | Configuration |
| --- | --- |
| HTTPS and HTTP redirect | Nginx; TLS 1.2/1.3, existing localhost certificate |
| Public ports | Only Nginx publishes loopback ports 8080 and 8443; Kestrel publishes none |
| Static assets | Nginx `/assets/`; missing files return 404 instead of HTML |
| Browser caching | Successful fingerprinted assets: one year, immutable; other assets: one hour; errors: private/no-store |
| API/page caching | Preserve application Cache-Control; default private/no-store; proxy cache disabled |
| Compression | gzip for text/CSS/JavaScript/JSON; Vary: Accept-Encoding |
| Request limits | Per observed IP: 20 requests/second with a burst of 100; authentication paths: 20/minute with a burst of 10 |
| Concurrent requests | 20 active connections per observed IP |
| Upload envelope | 80 MiB; application limits/type/signature/ownership checks still apply |
| Timeouts | Header 15s, body idle 60s, upstream connect 5s, upstream read idle 240s, upstream send 90s |
| Response security | Nginx owns common security headers; preserves the application CSP and cache decisions without duplicate headers |
| Errors | Edge 429/413 responses use private JSON problem details; edge 429 includes Retry-After: 5 |
| Logs | Method, path, observed address, status, request ID and upstream/limit status; access logs exclude query strings, cookies, request bodies and authorization headers |

The API's existing per-user and sign-in limits are stricter for sensitive operations. Edge limits count clients sharing a public/NAT address together; tune them for expected traffic rather than treating these defaults as a load-tested production capacity. The read timeout permits RAG's 210-second application deadline; it is an idle timeout, not a total request deadline. Requests are not automatically retried at the proxy, avoiding duplicate writes.

The proxy runs as the unprivileged `nginx` user, with all Linux capabilities dropped, no new privileges, a read-only filesystem and a 512 MiB temporary filesystem for upload/proxy buffers. The certificate/key are mounted read-only only into Nginx; Kestrel no longer needs certificate access.

## Trusted forwarding

The dedicated `edge` network contains only Nginx and the API. Defaults are:

```dotenv
EDGE_SUBNET=172.30.250.0/29
EDGE_PROXY_IP=172.30.250.2
EDGE_APP_RANGE=172.30.250.4/30
```

The proxy's address is fixed, and API containers only receive dynamic addresses from `EDGE_APP_RANGE` (`.4`–`.6`), so Docker can never give an API replica the proxy's trusted address. That range allows up to three API replicas (`docker compose up -d --scale app=3`); SignalR, sign-in abuse state and the privacy job are shared through Redis. The subnet was checked against the other Docker projects on this machine. If it conflicts elsewhere, change all three values together.

Nginx overwrites `X-Forwarded-For` with the socket peer address and `X-Forwarded-Proto` with the actual TLS scheme. Client `Forwarded`/`X-Forwarded-Host` values are removed. Kestrel trusts only the configured proxy IP, accepts one forwarding hop and requires matching header counts. Invalid proxy configuration fails closed. The upstream Host preserves the validated public origin so secure cookies, CSRF and redirects continue to work.

Nginx uses Docker DNS to re-resolve the API after container replacement. Keep Kestrel's host ports unpublished. If a load balancer/CDN is added ahead of Nginx, configure its exact trusted address ranges and real-IP handling deliberately; accepting arbitrary client forwarding headers would allow IP-limit bypass.

## Build and check

```powershell
./scripts/Initialize-LocalHttps.ps1 -Trust
docker compose build nginx app chat-functions
docker compose up -d
docker compose exec -T nginx nginx -t

# Existing application security assertions through the proxy.
./scripts/Test-Security.ps1
# Also verify a tiny synthetic upload, byte-range playback and fixture cleanup.
./scripts/Test-Security.ps1 -CheckProxyMedia

# Edge behavior; the optional burst uses only HEAD requests for static assets.
./scripts/Test-Nginx.ps1 -ExerciseRateLimit
```

The rate test makes 220 requests while rotating forged X-Forwarded-For values. Allow a few seconds for the IP burst allowance to refill afterward. It does not create posts, send messages or call an external model.

Validated: **25 live security/media assertions** (the existing 22 plus upload, range playback and cleanup), **12 Nginx edge assertions**, and **four Postman admin/header assertions** passed through Nginx with certificate verification enabled. The final bounded burst accepted 119 requests and rejected 101 at the edge; counts vary with timing. Docker inspection confirmed no published Kestrel port, and the Nginx runtime is unprivileged/read-only. The backend suite passed **225 tests**, including four new proxy-trust cases; 11 opt-in integration/provider checks were skipped in this run. The preceding security audit separately exercised real SQL/Redis/Chroma and the frontend/Python suites.

## Configuration files and public hosting

Active files are the root `Dockerfile`'s `nginx` build target, `docker-compose.yml`, `infra/nginx/nginx.conf` and `infra/nginx/proxy.conf`. The older standalone `Frontend/Dockerfile` configuration is not used by Compose.

For public hosting, configure the real domain in Nginx `server_name`, the HTTP redirect/public ports, the API `AllowedHosts` and allowed origins, and install a publicly trusted renewable certificate. Keep the local development certificate for local work. HSTS deliberately excludes localhost/127.0.0.1 so it does not force unrelated local development services onto HTTPS; it is enabled for configured public hostnames. Production infrastructure credentials and emulator isolation remain necessary, as described in the security audit.

References: [Nginx stable releases](https://nginx.org/en/download.html), [request limiting](https://nginx.org/en/docs/http/ngx_http_limit_req_module.html), [proxy directives](https://nginx.org/en/docs/http/ngx_http_proxy_module.html), [ASP.NET trusted proxy configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0).
