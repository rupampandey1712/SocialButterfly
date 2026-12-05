import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import AskFeed from "./AskFeed";
import { askFeed, fetchRagStatus } from "../../utils/rag";

vi.mock("../../utils/rag", () => ({ askFeed: vi.fn(), fetchRagStatus: vi.fn() }));
afterEach(cleanup);
beforeEach(() => {
  askFeed.mockReset(); fetchRagStatus.mockReset();
  fetchRagStatus.mockResolvedValue({ configured: true, available: true, cacheAvailable: true });
});
const answer = { answer: "The garden opens Sunday.", found: true, sources: [{ id: "post:12:0", postId: 12, author: "Ava", excerpt: "Our garden opens Sunday.", url: "/p/12" }] };

it("asks in the selected scope and links the answer back to its actual sources", async () => {
  askFeed.mockResolvedValue(answer);
  render(<MemoryRouter><AskFeed /></MemoryRouter>);
  fireEvent.change(screen.getByLabelText("What would you like to know?"), { target: { value: "When does the garden open?" } });
  fireEvent.change(screen.getByLabelText("Search scope"), { target: { value: "following" } });
  const button = screen.getByRole("button", { name: "Ask your feed" });
  await waitFor(() => expect(button.disabled).toBe(false));
  fireEvent.click(button);
  await screen.findByText("The garden opens Sunday.");
  expect(askFeed).toHaveBeenCalledWith("When does the garden open?", "following", expect.any(AbortSignal));
  expect(screen.getByText("Ava").closest("a").getAttribute("href")).toBe("/p/12");
});

it("cancels pending work and ignores a response that arrives after cancellation", async () => {
  let resolve;
  askFeed.mockImplementation(() => new Promise((next) => { resolve = next; }));
  render(<MemoryRouter><AskFeed /></MemoryRouter>);
  fireEvent.change(screen.getByLabelText("What would you like to know?"), { target: { value: "When is the opening?" } });
  await waitFor(() => expect(screen.getByRole("button", { name: "Ask your feed" }).disabled).toBe(false));
  fireEvent.click(screen.getByRole("button", { name: "Ask your feed" }));
  fireEvent.click(await screen.findByRole("button", { name: "Cancel" }));
  expect(askFeed.mock.calls[0][2].aborted).toBe(true);
  await act(async () => resolve(answer));
  expect(screen.queryByText("The garden opens Sunday.")).toBeNull();
});

it("shows unavailable and retry states and still allows search when only caching is unavailable", async () => {
  fetchRagStatus.mockRejectedValueOnce(new Error("offline")).mockResolvedValue({ configured: true, available: true, cacheAvailable: false });
  askFeed.mockRejectedValueOnce({ response: { data: { message: "The feed changed. Please try again." } } }).mockResolvedValue({ answer: "No relevant posts found.", sources: [], found: false });
  render(<MemoryRouter><AskFeed /></MemoryRouter>);
  fireEvent.click(await screen.findByRole("button", { name: "Check again" }));
  fireEvent.change(screen.getByLabelText("What would you like to know?"), { target: { value: "Any garden events?" } });
  await waitFor(() => expect(screen.getByRole("button", { name: "Ask your feed" }).disabled).toBe(false));
  fireEvent.click(screen.getByRole("button", { name: "Ask your feed" }));
  await screen.findByRole("alert");
  fireEvent.click(screen.getByRole("button", { name: "Ask your feed" }));
  await screen.findByText("No relevant posts found.");
  expect(screen.queryByRole("heading", { name: "Explore the sources" })).toBeNull();
});

it("supports Ctrl+Enter while preserving ordinary Enter and IME composition", async () => {
  askFeed.mockResolvedValue(answer);
  render(<MemoryRouter><AskFeed /></MemoryRouter>);
  const field = screen.getByLabelText("What would you like to know?");
  fireEvent.change(field, { target: { value: "When is the opening?" } });
  await waitFor(() => expect(screen.getByRole("button", { name: "Ask your feed" }).disabled).toBe(false));
  fireEvent.keyDown(field, { key: "Enter" });
  fireEvent.keyDown(field, { key: "Enter", ctrlKey: true, isComposing: true });
  expect(askFeed).not.toHaveBeenCalled();
  fireEvent.keyDown(field, { key: "Enter", ctrlKey: true });
  await waitFor(() => expect(askFeed).toHaveBeenCalledTimes(1));
});
