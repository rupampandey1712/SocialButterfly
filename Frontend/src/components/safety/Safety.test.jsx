import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import axios from "axios";
import Chat from "../../pages/chat/Chat";
import AudienceSection from "../../pages/settings/AudienceSection";
import { BlockDialog, ReportDialog } from "./SafetyDialogs";

const { inbox } = vi.hoisted(() => ({ inbox: { unreadCount: 0, requestCount: 1, error: "", refresh: vi.fn(), conversations: [], requests: [
  { userId: 3, name: "Mia", imagePath: null, unreadCount: 1, state: "RequestReceived", lastMessage: { id: 9, senderId: 3, receiverId: 2, content: "", sentAt: "2026-11-12T10:00:00Z" } },
] } }));
vi.mock("axios", () => ({ default: { get: vi.fn(), put: vi.fn(), post: vi.fn(), delete: vi.fn() } }));
vi.mock("../topbar/Topbar", () => ({ default: () => null }));
vi.mock("../../utils/session", () => ({ getCurrentUser: () => ({ id: 2, username: "leo.park", name: "Leo Park" }) }));
vi.mock("../chat/ChatInboxProvider", () => ({ useChatInbox: () => inbox }));
beforeEach(() => { vi.clearAllMocks(); sessionStorage.setItem("Id", "2"); });
afterEach(cleanup);

it("shows a message request's sender but never loads its messages until accepted", async () => {
  axios.get.mockImplementation((url) => Promise.resolve({ data:
    url.includes("/with/3/status") ? { state: "RequestReceived", pendingCount: 2 } :
    url.includes("Account") ? [{ id: 3, name: "Mia" }] : [] }));
  axios.post.mockResolvedValue({ data: { state: "Open" } });
  render(<MemoryRouter><Chat /></MemoryRouter>);

  // Request senders are not in the main Messages list.
  expect(screen.queryByRole("button", { name: /^Mia/ })).toBeNull();
  fireEvent.click(screen.getByRole("tab", { name: "Requests (1)" }));
  fireEvent.click(screen.getByRole("button", { name: /Mia/ }));

  await screen.findByRole("heading", { name: "Mia wants to send you a message" });
  expect(screen.getByText(/2 messages are waiting/)).toBeTruthy();
  expect(screen.queryByLabelText("Message")).toBeNull();
  expect(axios.get.mock.calls.some(([url]) => url.includes("/with/3?limit"))).toBe(false);
  expect(axios.put).not.toHaveBeenCalled(); // never marked read

  fireEvent.click(screen.getByRole("button", { name: "Accept" }));
  await waitFor(() => expect(axios.post).toHaveBeenCalledWith(expect.stringContaining("/api/Chat/requests/3/accept")));
  await screen.findByLabelText("Message");
});

it("tells the sender their first message to a non-friend is a request", async () => {
  inbox.requests = [];
  axios.get.mockImplementation((url) => Promise.resolve({ data:
    url.includes("/status") ? { state: "None" } : url.includes("Account") ? [{ id: 5, name: "Sam" }] : [] }));
  render(<MemoryRouter><Chat /></MemoryRouter>);
  fireEvent.click(await screen.findByRole("button", { name: "Sam" }));
  expect(await screen.findByText(/your first message will arrive as a request/)).toBeTruthy();
});

it("reports content with a chosen reason and optional details", async () => {
  axios.post.mockResolvedValue({ data: { id: 1 } });
  const onBlock = vi.fn();
  render(<MemoryRouter><ReportDialog targetType="Post" targetId={20} subject="Leo" onClose={() => {}} onBlock={onBlock} /></MemoryRouter>);
  const submit = screen.getByRole("button", { name: "Submit report" });
  expect(submit.disabled).toBe(true); // a reason is required
  fireEvent.click(screen.getByLabelText("Harassment or bullying"));
  fireEvent.change(screen.getByLabelText(/Anything else we should know/), { target: { value: "  Repeated insults  " } });
  fireEvent.click(submit);
  await waitFor(() => expect(axios.post).toHaveBeenCalledWith(expect.stringContaining("/api/Reports"),
    { targetType: "Post", targetId: 20, reason: "Harassment", details: "Repeated insults" }));
  expect(await screen.findByRole("heading", { name: "Thanks for reporting" })).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Block Leo" }));
  await waitFor(() => expect(onBlock).toHaveBeenCalled());
});

it("explains blocking before blocking", async () => {
  axios.post.mockResolvedValue({ data: { blocked: true } });
  const onBlocked = vi.fn();
  render(<BlockDialog user={{ id: 7, name: "Kai" }} onClose={() => {}} onBlocked={onBlocked} />);
  expect(screen.getByText(/They won't be notified/)).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Block" }));
  await waitFor(() => expect(axios.post).toHaveBeenCalledWith(expect.stringContaining("/api/Blocks/7")));
  await waitFor(() => expect(onBlocked).toHaveBeenCalled());
});

it("switches to a private account and unblocks people from Settings", async () => {
  axios.get.mockResolvedValue({ data: [{ id: 7, name: "Kai", imagePath: null }] });
  axios.delete.mockResolvedValue({ data: { blocked: false } });
  const onSave = vi.fn().mockResolvedValue({});
  const Toggle = ({ checked, onChange, label }) => <label>{label}<input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} /></label>;
  render(<MemoryRouter><AudienceSection settings={{ isPrivate: false }} onSave={onSave} Toggle={Toggle} /></MemoryRouter>);
  fireEvent.click(screen.getByLabelText("Private account"));
  await waitFor(() => expect(onSave).toHaveBeenCalledWith({ IsPrivate: true }, "Your account is now private"));
  fireEvent.click(await screen.findByRole("button", { name: "Unblock" }));
  await waitFor(() => expect(axios.delete).toHaveBeenCalledWith(expect.stringContaining("/api/Blocks/7")));
  expect(await screen.findByText("You haven't blocked anyone.")).toBeTruthy();
});
