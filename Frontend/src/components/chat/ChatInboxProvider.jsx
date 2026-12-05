import { createContext, useCallback, useContext, useEffect, useRef, useState } from "react";
import axios from "axios";
import { getApiUrl } from "../../utils/api";
import { getCurrentUser } from "../../utils/session";
import { showToast } from "../toast/Toaster";
import { createChatConnection } from "../../utils/realtime";

const emptyInbox = { conversations: [], unreadCount: 0, requests: [], requestCount: 0 };
const ChatInboxContext = createContext({ ...emptyInbox, error: "", refresh: async () => {}, connected: false, subscribe: () => () => {} });
// Polling is only a fallback: fast while the real-time connection is down, a slow safety net while it is up.
const disconnectedPollMs = 3000;
const connectedPollMs = 60000;
export const useChatInbox = () => useContext(ChatInboxContext);

export default function ChatInboxProvider({ enabled, children }) {
  const userId = getCurrentUser().id;
  const [inbox, setInbox] = useState(emptyInbox);
  const [error, setError] = useState("");
  const previous = useRef(null);
  const previousRequests = useRef(null);
  const version = useRef(0);
  const activeRequest = useRef(null);
  const refreshAgain = useRef(false);
  const listeners = useRef(new Set());
  const [connected, setConnected] = useState(false);
  const refresh = useCallback(async () => {
    if (!enabled || !userId) return;
    // A pushed change that arrives mid-request must not be lost: run once more afterwards.
    if (activeRequest.current) { refreshAgain.current = true; return; }
    const request = ++version.current;
    activeRequest.current = request;
    try {
      const { data } = await axios.get(getApiUrl("/api/Chat/inbox"));
      if (request !== version.current) return;
      if (previous.current) {
        for (const row of data.conversations) {
          const old = previous.current.find((item) => item.userId === row.userId);
          if (row.unreadCount > 0 && row.lastMessage.senderId !== userId && old?.lastMessage.messageId !== row.lastMessage.messageId) {
            showToast(`New message from ${row.name || "a connection"}`);
          }
        }
      }
      const requests = data.requests ?? [];
      if (previousRequests.current) {
        for (const row of requests) {
          if (!previousRequests.current.some((item) => item.userId === row.userId)) showToast(`${row.name || "Someone"} wants to send you a message`);
        }
      }
      previous.current = data.conversations;
      previousRequests.current = requests;
      setInbox({ ...emptyInbox, ...data, requests }); setError("");
    } catch {
      if (request === version.current) setError("Inbox updates unavailable. Retrying…");
    } finally {
      if (activeRequest.current === request) {
        activeRequest.current = null;
        if (refreshAgain.current) { refreshAgain.current = false; refresh(); }
      }
    }
  }, [enabled, userId]);

  /** Chat views listen for pushed events: (type, payload) => void. Returns an unsubscribe function. */
  const subscribe = useCallback((listener) => {
    listeners.current.add(listener);
    return () => listeners.current.delete(listener);
  }, []);

  useEffect(() => {
    previous.current = null; previousRequests.current = null; setInbox(emptyInbox); setError("");
    refresh();
    const visible = () => { if (document.visibilityState === "visible") refresh(); };
    window.addEventListener("focus", refresh);
    document.addEventListener("visibilitychange", visible);
    return () => { ++version.current; activeRequest.current = null; refreshAgain.current = false; window.removeEventListener("focus", refresh); document.removeEventListener("visibilitychange", visible); };
  }, [refresh]);

  useEffect(() => {
    const interval = setInterval(refresh, connected ? connectedPollMs : disconnectedPollMs);
    return () => clearInterval(interval);
  }, [refresh, connected]);

  useEffect(() => {
    if (!enabled || !userId) return undefined;
    let stopped = false;
    let attempt = 0;
    let retryTimer;
    let connection;
    try { connection = createChatConnection(); } catch { return undefined; } // Polling still works.
    const emit = (type, payload) => listeners.current.forEach((listener) => {
      try { listener(type, payload); } catch { /* One view's failure must not block the others. */ }
    });
    connection.on("MessageCreated", (message) => emit("MessageCreated", message));
    connection.on("MessagesRead", (receipt) => emit("MessagesRead", receipt));
    connection.on("ConversationChanged", (change) => emit("ConversationChanged", change));
    connection.on("InboxChanged", () => refresh());
    connection.onreconnecting(() => setConnected(false));
    // Pushes sent while disconnected are gone; catch up from the API.
    connection.onreconnected(() => { setConnected(true); refresh(); });
    const start = async () => {
      try {
        await connection.start();
        if (stopped) { connection.stop(); return; }
        attempt = 0;
        setConnected(true);
        refresh();
      } catch {
        if (!stopped) retryTimer = setTimeout(start, Math.min(30000, 1000 * 2 ** attempt++));
      }
    };
    // Automatic reconnect gave up or the server closed the socket (e.g. the session expired).
    connection.onclose(() => { setConnected(false); if (!stopped) retryTimer = setTimeout(start, Math.min(30000, 1000 * 2 ** attempt++)); });
    start();
    return () => { stopped = true; clearTimeout(retryTimer); setConnected(false); connection.stop(); };
  }, [enabled, userId, refresh]);

  return <ChatInboxContext.Provider value={{ ...inbox, error, refresh, connected, subscribe }}>{children}</ChatInboxContext.Provider>;
}
