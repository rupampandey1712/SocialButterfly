import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import axios from "axios";
import Chat from "./Chat";

const { inbox, push } = vi.hoisted(() => ({ push: { listener: null }, inbox: { unreadCount: 1, error: "", refresh: vi.fn(), connected: true,
  subscribe: (listener) => { push.listener = listener; return () => { if (push.listener === listener) push.listener = null; }; }, conversations: [
  { userId: 1, name: "Ava", imagePath: null, unreadCount: 1, lastMessage: { messageId: "m", senderId: 1, content: "Hello Leo" } },
] } }));
vi.mock("axios", () => ({ default: { get: vi.fn(), put: vi.fn(), post: vi.fn() } }));
vi.mock("../../components/topbar/Topbar", () => ({ default: () => null }));
vi.mock("../../utils/session", () => ({ getCurrentUser: () => ({ id: 2, username: "leo.park", name: "Leo Park" }) }));
vi.mock("../../components/chat/ChatInboxProvider", () => ({ useChatInbox: () => inbox }));
afterEach(cleanup);

it("groups nearby messages, separates days and preserves Enter versus Shift+Enter", async () => {
  sessionStorage.setItem("Id", "2");
  const messages = [
    { messageId: "one", senderId: 1, receiverId: 2, content: "First hello", sentAt: "2026-11-02T12:00:00Z", isRead: true },
    { messageId: "two", senderId: 1, receiverId: 2, content: "Second hello", sentAt: "2026-11-02T12:01:00Z", isRead: true },
    { messageId: "three", senderId: 2, receiverId: 1, content: "Next day", sentAt: "2026-11-03T12:00:00Z", isRead: true },
  ];
  axios.get.mockImplementation((url) => Promise.resolve({ data: url.includes("/status") ? { state: "Open" } : url.includes("Account") ? [{ id: 1, name: "Ava" }] : messages }));
  axios.post.mockResolvedValue({ data: {} });
  const { container } = render(<MemoryRouter><Chat /></MemoryRouter>);
  fireEvent.click(screen.getByRole("button", { name: "Ava, 1 unread messages" }));
  await screen.findByText("Second hello");
  expect(container.querySelectorAll(".chatDateSeparator")).toHaveLength(2);
  expect(container.querySelectorAll(".chatMessageMeta")).toHaveLength(2);
  expect(screen.getByText("First hello").closest("article").classList.contains("isGroupEnd")).toBe(false);
  expect(screen.getByText("Second hello").closest("article").classList.contains("isGroupStart")).toBe(false);
  const composer = screen.getByLabelText("Message");
  fireEvent.change(composer, { target: { value: "Keyboard hello" } });
  fireEvent.keyDown(composer, { key: "Enter", shiftKey: true });
  expect(axios.post).not.toHaveBeenCalled();
  fireEvent.keyDown(composer, { key: "Enter" });
  await waitFor(() => expect(axios.post).toHaveBeenCalledWith(expect.stringContaining("/api/Chat"), expect.objectContaining({ content: "Keyboard hello", receiverId: 1 }), {}));
});

it("shows received conversations, preview and unread badge immediately and loads their messages", async () => {
  sessionStorage.setItem("Id", "2");
  axios.get.mockImplementation((url) => Promise.resolve({ data: url.includes("/status") ? { state: "Open" } : url.includes("Account") ? [{ id: 1, name: "Ava" }, { id: 3, name: "Sam" }] : [
    { messageId: "m", senderId: 1, receiverId: 2, content: "Hello Leo", sentAt: "2026-11-04T10:00:00Z", isRead: false },
  ] }));
  axios.put.mockResolvedValue({ data: { markedRead: 1 } });
  render(<MemoryRouter><Chat /></MemoryRouter>);
  expect(screen.getByRole("button", { name: "Ava, 1 unread messages" })).toBeTruthy();
  expect(axios.put).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole("button", { name: "Ava, 1 unread messages" }));
  await waitFor(() => expect(screen.getAllByText("Hello Leo")).toHaveLength(2));
  await waitFor(() => expect(axios.put).toHaveBeenCalledWith(expect.stringContaining("/with/1/read"), {}, {}));
  expect(inbox.refresh).toHaveBeenCalled();
  expect(screen.getByLabelText("Message")).toBeTruthy();
  fireEvent.change(screen.getByLabelText("Search conversations"), { target: { value: "Sam" } });
  expect(screen.queryByRole("button", { name: "Ava, 1 unread messages" })).toBeNull();
  fireEvent.click(screen.getByRole("button", { name: "Sam" }));
  await waitFor(() => expect(screen.getByRole("heading", { name: "Sam" })).toBeTruthy());
  fireEvent.click(screen.getByLabelText("Back to messages"));
  expect(screen.getByRole("heading", { name: "Your conversations live here" })).toBeTruthy();
});

it("sends a GIF without text and keeps the original file and message ID for failed-send retries", async () => {
  sessionStorage.setItem("Id", "2");
  Object.defineProperty(URL, "createObjectURL", { configurable: true, value: vi.fn(() => "blob:gif") });
  Object.defineProperty(URL, "revokeObjectURL", { configurable: true, value: vi.fn() });
  axios.get.mockImplementation((url) => Promise.resolve({ data: url.includes("/status") ? { state: "Open" } : url.includes("Account") ? [{ id: 1, name: "Ava" }] : [] }));
  const asset = { id: "attachment-id", url: "/api/Media/attachment-id", type: "gif", name: "hello.gif" };
  let sends = 0;
  axios.post.mockImplementation((url) => url.endsWith("/Media") ? Promise.resolve({ data: asset }) : ++sends === 1 ? Promise.reject(new Error("offline")) : Promise.resolve({ data: {} }));
  const { container } = render(<MemoryRouter><Chat /></MemoryRouter>);
  fireEvent.click(screen.getByRole("button", { name: "Ava, 1 unread messages" }));
  const send = await screen.findByRole("button", { name: "Send message" });
  expect(send.disabled).toBe(true);
  fireEvent.change(container.querySelector('input[accept="image/gif,.gif"]'), { target: { files: [new File(["GIF89a"], "hello.gif", { type: "image/gif" })] } });
  expect(send.disabled).toBe(false);
  fireEvent.click(send);
  await screen.findByText("Your message could not be sent. Please try again.");
  expect(screen.getByRole("button", { name: "Remove attachment" })).toBeTruthy();
  fireEvent.click(send);
  await waitFor(() => expect(sends).toBe(2));
  await waitFor(() => expect(screen.queryByRole("button", { name: "Remove attachment" })).toBeNull());
  const requests = axios.post.mock.calls.filter(([url]) => url.endsWith("/Chat"));
  expect(requests[0][1]).toEqual(requests[1][1]);
  expect(requests[0][1].attachmentId).toBe("attachment-id");
  expect(requests[0][1].content).toBe("");
  expect(axios.post.mock.calls.filter(([url]) => url.endsWith("/Media"))).toHaveLength(1);
});

it("shows pushed messages in the open conversation, marks them read, and applies read receipts", async () => {
  sessionStorage.setItem("Id", "2");
  axios.get.mockImplementation((url) => Promise.resolve({ data: url.includes("/status") ? { state: "Open" } : url.includes("Account") ? [{ id: 1, name: "Ava" }, { id: 3, name: "Sam" }] : [
    { id: 10, messageId: "mine", senderId: 2, receiverId: 1, content: "Are you there?", sentAt: "2026-11-04T10:00:00Z", isRead: false },
  ] }));
  axios.put.mockReset();
  axios.put.mockResolvedValue({ data: { markedRead: 1 } });
  render(<MemoryRouter><Chat /></MemoryRouter>);
  fireEvent.click(screen.getByRole("button", { name: "Ava, 1 unread messages" }));
  await screen.findByText("Are you there?");
  await waitFor(() => expect(push.listener).toBeTruthy());

  // Another conversation's message is ignored here.
  act(() => push.listener("MessageCreated", { id: 11, messageId: "other", senderId: 3, receiverId: 2, content: "From Sam", sentAt: "2026-11-04T10:01:00Z", isRead: false }));
  expect(screen.queryByText("From Sam")).toBeNull();

  act(() => push.listener("MessageCreated", { id: 12, messageId: "reply", senderId: 1, receiverId: 2, content: "Yes, here!", sentAt: "2026-11-04T10:02:00Z", isRead: false }));
  expect(await screen.findByText("Yes, here!")).toBeTruthy();
  await waitFor(() => expect(axios.put).toHaveBeenCalledWith(expect.stringContaining("/with/1/read"), {}, {}));

  expect(screen.queryByText(/· Read/)).toBeNull();
  act(() => push.listener("MessagesRead", { readerId: 1 }));
  expect(screen.getByText("Are you there?").closest("article").textContent).toContain("Read");
});
