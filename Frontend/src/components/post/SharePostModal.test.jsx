import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import axios from "axios";
import SharePostModal from "./SharePostModal";

vi.mock("axios", () => ({ default: { get: vi.fn(), post: vi.fn() } }));
vi.mock("../../utils/session", () => ({ getCurrentUser: () => ({ id: 1 }) }));
vi.mock("../toast/Toaster", () => ({ showToast: vi.fn() }));
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it("deduplicates connections, sends only to selected people, and retries only failures", async () => {
  axios.get.mockImplementation((url) => Promise.resolve({ data: url.includes("/friends") ? [{ id: 2, name: "Ada" }, { id: 3, name: "Sam" }] : [{ id: 2, name: "Ada" }, { id: 1, name: "Me" }] }));
  axios.post.mockImplementation((url, body) => body.receiverId === 3 ? Promise.reject(new Error("offline")) : Promise.resolve({ status: 202 }));
  const close = vi.fn();
  render(<SharePostModal post={{ id: 42 }} onClose={close} />);
  await screen.findByText("Ada");
  expect(screen.getAllByText("Ada")).toHaveLength(1);
  expect(screen.queryByText("Me")).toBeNull();
  fireEvent.click(screen.getByRole("checkbox", { name: "Ada" }));
  fireEvent.click(screen.getByRole("checkbox", { name: "Sam" }));
  fireEvent.change(screen.getByLabelText("Add a message"), { target: { value: "Look! 🦋" } });
  fireEvent.click(screen.getByRole("button", { name: "Send (2)" }));
  await screen.findByRole("alert");
  expect(close).not.toHaveBeenCalled();
  expect(screen.getByRole("checkbox", { name: "Ada" }).checked).toBe(false);
  expect(screen.getByRole("checkbox", { name: "Sam" }).checked).toBe(true);
  const failedBody = axios.post.mock.calls[1][1];
  expect(failedBody.content).toBe(`Look! 🦋\n\n${window.location.origin}/p/42`);
  axios.post.mockResolvedValue({ status: 202 });
  fireEvent.click(screen.getByRole("button", { name: "Send (1)" }));
  await waitFor(() => expect(close).toHaveBeenCalledTimes(1));
  expect(axios.post).toHaveBeenCalledTimes(3);
  expect(axios.post.mock.calls[2][1]).toEqual(failedBody);
});

it("offers link sharing when connections cannot be loaded", async () => {
  axios.get.mockRejectedValue(new Error("offline"));
  render(<SharePostModal post={{ id: 42 }} onClose={() => {}} />);
  await screen.findByRole("alert");
  expect(screen.getByRole("button", { name: "Copy link" })).toBeTruthy();
  expect(screen.getByRole("button", { name: "Send" }).disabled).toBe(true);
});

it("sends a selected share with Ctrl+Enter, preserving Enter and composition in the note", async () => {
  axios.get.mockResolvedValue({ data: [{ id: 2, name: "Ada" }] });
  axios.post.mockResolvedValue({ status: 202 });
  const close = vi.fn();
  render(<SharePostModal post={{ id: 42 }} onClose={close} />);
  await screen.findByText("Ada");
  fireEvent.click(screen.getByRole("checkbox", { name: "Ada" }));
  const note = screen.getByLabelText("Add a message");
  fireEvent.keyDown(note, { key: "Enter" });
  fireEvent.keyDown(note, { key: "Enter", ctrlKey: true, isComposing: true });
  expect(axios.post).not.toHaveBeenCalled();
  fireEvent.keyDown(note, { key: "Enter", ctrlKey: true });
  await waitFor(() => expect(close).toHaveBeenCalledTimes(1));
  expect(axios.post).toHaveBeenCalledTimes(1);
});

it("does not send a share when Ctrl+Enter is pressed inside its nested emoji dialog", async () => {
  axios.get.mockResolvedValue({ data: [{ id: 2, name: "Ada" }] });
  render(<SharePostModal post={{ id: 42 }} onClose={() => {}} />);
  await screen.findByText("Ada");
  fireEvent.click(screen.getByRole("checkbox", { name: "Ada" }));
  fireEvent.click(screen.getByLabelText("Add emoji"));
  fireEvent.keyDown(screen.getByLabelText("Search emoji"), { key: "Enter", ctrlKey: true });
  expect(axios.post).not.toHaveBeenCalled();
});

it("offers WhatsApp and email drafts with the note even when connections fail", async () => {
  axios.get.mockRejectedValue(new Error("offline"));
  render(<SharePostModal post={{ id: 42, user: { name: "Ava" } }} onClose={() => {}} />);
  await screen.findByRole("alert");
  fireEvent.change(screen.getByLabelText("Add a message"), { target: { value: "Look 🦋 & enjoy" } });
  const whatsapp = screen.getByRole("link", { name: "WhatsApp" });
  expect(new URL(whatsapp.href).searchParams.get("text")).toBe(`Look 🦋 & enjoy\n\n${window.location.origin}/p/42`);
  expect(whatsapp.rel).toContain("noopener"); expect(whatsapp.target).toBe("_blank");
  const email = new URL(screen.getByRole("link", { name: "Email" }).href);
  expect(email.protocol).toBe("mailto:");
  expect(email.searchParams.get("subject")).toBe("Ava's post on SocialButterfly");
  expect(email.searchParams.get("body")).toContain("Look 🦋 & enjoy");
  expect(screen.getByRole("button", { name: "Bluetooth / nearby" })).toBeTruthy();
  expect(axios.post).not.toHaveBeenCalled();
});

it("opens the native share sheet without queuing a direct message and ignores cancellation", async () => {
  axios.get.mockResolvedValue({ data: [{ id: 2, name: "Ada" }] });
  const share = vi.fn().mockRejectedValue(new DOMException("Canceled", "AbortError"));
  vi.stubGlobal("navigator", { share });
  render(<SharePostModal post={{ id: 42 }} onClose={() => {}} />);
  await screen.findByText("Ada"); fireEvent.click(screen.getByRole("checkbox", { name: "Ada" }));
  const more = screen.getByRole("button", { name: "More apps" });
  fireEvent.keyDown(more, { key: "Enter", ctrlKey: true });
  expect(axios.post).not.toHaveBeenCalled();
  fireEvent.click(more);
  await waitFor(() => expect(share).toHaveBeenCalledTimes(1));
  await waitFor(() => expect(more.disabled).toBe(false));
  expect(share.mock.calls[0][0].url).toBe(`${window.location.origin}/p/42`);
  expect(screen.queryByRole("alert")).toBeNull(); expect(axios.post).not.toHaveBeenCalled();
});

it("shares a link file for Bluetooth and offers a download if the device rejects sharing", async () => {
  axios.get.mockResolvedValue({ data: [] });
  const share = vi.fn().mockRejectedValue(new DOMException("Not allowed", "NotAllowedError"));
  vi.stubGlobal("navigator", { share, canShare: () => true });
  render(<SharePostModal post={{ id: 42 }} onClose={() => {}} />);
  fireEvent.click(screen.getByRole("button", { name: "Bluetooth / nearby" }));
  await screen.findByRole("button", { name: "Save link file" });
  expect(share.mock.calls[0][0].files[0].name).toBe("socialbutterfly-post-42.txt");
  expect(axios.post).not.toHaveBeenCalled();
});

it("keeps direct links available when the browser has no native sharing", async () => {
  axios.get.mockResolvedValue({ data: [] });
  vi.stubGlobal("navigator", {});
  render(<SharePostModal post={{ id: 42 }} onClose={() => {}} />);
  expect(screen.getByRole("button", { name: "More apps" }).disabled).toBe(true);
  expect(screen.getByRole("link", { name: "WhatsApp" })).toBeTruthy();
  expect(screen.getByRole("link", { name: "Email" })).toBeTruthy();
  expect(screen.getByRole("button", { name: "Bluetooth / nearby" }).disabled).toBe(false);
});
