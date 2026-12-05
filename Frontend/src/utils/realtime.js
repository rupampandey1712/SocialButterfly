import { HttpTransportType, HubConnectionBuilder, LogLevel } from "@microsoft/signalr";

/** Same-origin hub (Vite proxies it in development) so the HttpOnly session cookie authenticates it. */
export const CHAT_HUB_PATH = "/api/hubs/chat";

/**
 * One push-only connection per signed-in tab. Messages are still sent with POST /api/Chat;
 * the server pushes saved messages, read receipts and inbox changes here.
 *
 * WebSockets only, without the negotiate round trip: with several API replicas behind a load
 * balancer, negotiate and the socket could land on different replicas and the connection would
 * fail ("connection ID is not present on the server"). A single WebSocket request works on any
 * replica without sticky sessions. Where WebSockets are blocked, ChatInboxProvider keeps polling.
 */
export function createChatConnection() {
  return new HubConnectionBuilder()
    .withUrl(new URL(CHAT_HUB_PATH, window.location.origin).href, {
      skipNegotiation: true,
      transport: HttpTransportType.WebSockets,
      withCredentials: true,
    })
    // Keep retrying forever with capped backoff; callers fall back to polling while disconnected.
    .withAutomaticReconnect({
      nextRetryDelayInMilliseconds: ({ previousRetryCount }) => Math.min(30000, 1000 * 2 ** previousRetryCount) + Math.random() * 1000,
    })
    .configureLogging(LogLevel.Warning)
    .build();
}
