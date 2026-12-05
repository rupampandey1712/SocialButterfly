import { useEffect } from "react";
import { act, cleanup, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import axios from "axios";
import ChatInboxProvider, { useChatInbox } from "./ChatInboxProvider";
import { showToast } from "../toast/Toaster";

vi.mock("axios", () => ({ default: { get: vi.fn() } }));
vi.mock("../../utils/session", () => ({ getCurrentUser: () => ({ id: 2 }) }));
vi.mock("../toast/Toaster", () => ({ showToast: vi.fn() }));
const { hub } = vi.hoisted(() => ({ hub: {
  handlers: {},
  on(name, handler) { this.handlers[name] = handler; },
  onreconnecting(handler) { this.reconnecting = handler; },
  onreconnected(handler) { this.reconnected = handler; },
  onclose(handler) { this.closed = handler; },
  start: vi.fn(() => Promise.resolve()),
  stop: vi.fn(() => Promise.resolve()),
} }));
vi.mock("../../utils/realtime", () => ({ createChatConnection: () => hub }));
afterEach(() => { cleanup(); vi.useRealTimers(); });
function Count() { const { unreadCount, conversations } = useChatInbox(); return <output>{unreadCount}:{conversations[0]?.name}</output>; }

it("loads unread inbox, announces new arrivals once, and refreshes cleared counts on focus", async () => {
  axios.get.mockResolvedValue({ data: { conversations: [], unreadCount: 0 } });
  render(<ChatInboxProvider enabled><Count /></ChatInboxProvider>);
  await waitFor(() => expect(axios.get).toHaveBeenCalled());
  vi.useFakeTimers();
  const row = { userId: 1, name: "Ava", unreadCount: 1, lastMessage: { messageId: "new", senderId: 1 } };
  axios.get.mockResolvedValue({ data: { conversations: [row], unreadCount: 1 } });
  await act(async () => window.dispatchEvent(new Event("focus")));
  expect(screen.getByRole("status").textContent).toBe("1:Ava");
  expect(showToast).toHaveBeenCalledWith("New message from Ava");
  await act(async () => window.dispatchEvent(new Event("focus")));
  expect(showToast).toHaveBeenCalledTimes(1);
  axios.get.mockResolvedValue({ data: { conversations: [{ ...row, unreadCount: 0 }], unreadCount: 0 } });
  await act(async () => window.dispatchEvent(new Event("focus")));
  expect(screen.getByRole("status").textContent).toBe("0:Ava");
});

it("refreshes on pushed inbox changes, forwards chat events, and catches up after reconnecting", async () => {
  axios.get.mockReset();
  axios.get.mockResolvedValue({ data: { conversations: [], unreadCount: 0 } });
  const events = [];
  function Listener() {
    const { subscribe, connected } = useChatInbox();
    useEffect(() => subscribe((type, payload) => events.push([type, payload])), [subscribe]);
    return <output>{connected ? "live" : "offline"}</output>;
  }
  render(<ChatInboxProvider enabled><Listener /></ChatInboxProvider>);
  await screen.findByText("live");
  await waitFor(() => expect(axios.get).toHaveBeenCalled());
  const calls = axios.get.mock.calls.length;

  await act(async () => hub.handlers.InboxChanged());
  await waitFor(() => expect(axios.get.mock.calls.length).toBeGreaterThan(calls));

  const message = { messageId: "pushed", senderId: 1, receiverId: 2, content: "Hi" };
  act(() => hub.handlers.MessageCreated(message));
  act(() => hub.handlers.MessagesRead({ readerId: 1 }));
  expect(events).toEqual([["MessageCreated", message], ["MessagesRead", { readerId: 1 }]]);

  act(() => hub.reconnecting());
  expect(screen.getByText("offline")).toBeTruthy();
  const beforeReconnect = axios.get.mock.calls.length;
  await act(async () => hub.reconnected());
  expect(screen.getByText("live")).toBeTruthy();
  await waitFor(() => expect(axios.get.mock.calls.length).toBeGreaterThan(beforeReconnect));
});
