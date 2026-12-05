import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import axios from "axios";
import { Reports } from "./Moderation";

vi.mock("axios", () => ({ default: { get: vi.fn(), post: vi.fn() } }));
afterEach(cleanup);

const report = {
  id: 4, targetType: "Post", targetId: 20, reason: "Hate", status: "Open", createdAt: "2026-11-12T10:00:00Z",
  contentSnapshot: "reported caption", details: "Slur in caption", contentRemoved: false, openReportsOnTarget: 2,
  targetUser: { id: 2, name: "Leo", isSuspended: false }, reporter: { id: 3, name: "Mia" },
};

it("shows the reported content and requires a second click before removing it", async () => {
  axios.get.mockResolvedValue({ data: [report] });
  axios.post.mockResolvedValue({ data: { ...report, status: "Actioned", contentRemoved: true } });
  render(<MemoryRouter><Reports /></MemoryRouter>);

  expect(await screen.findByText("reported caption")).toBeTruthy();
  expect(screen.getByText("2 open reports")).toBeTruthy();
  fireEvent.change(screen.getByLabelText(/Decision note/), { target: { value: "Hate speech" } });

  fireEvent.click(screen.getByRole("button", { name: "Remove post" }));
  expect(axios.post).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole("button", { name: "Click again to confirm" }));

  await waitFor(() => expect(axios.post).toHaveBeenCalledWith(expect.stringContaining("/api/Moderation/reports/4/resolve"),
    { action: "RemoveContent", note: "Hate speech" }));
  expect(await screen.findByRole("heading", { name: "All caught up" })).toBeTruthy();
});
