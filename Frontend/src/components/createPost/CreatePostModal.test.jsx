import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import CreatePostModal from "./CreatePostModal";
import { createPost } from "../../utils/posts";

vi.mock("../modal/AnimatedModal", () => ({ default: ({ children }) => children(() => {}) }));
vi.mock("../../utils/posts", () => ({ createPost: vi.fn() }));
vi.mock("../../utils/session", () => ({ getCurrentUser: () => ({ id: 1, name: "Test", image: "/avatar.png" }) }));
afterEach(cleanup);

it("opens generated content for editing without publishing it", () => {
  render(<CreatePostModal initialCaption="Reviewed caption" onClose={() => {}} />);
  expect(screen.getByLabelText("Caption").value).toBe("Reviewed caption");
  expect(screen.getByRole("button", { name: "Share" }).disabled).toBe(false);
  expect(createPost).not.toHaveBeenCalled();
});

it("preserves the original media selection flow when no draft is supplied", () => {
  render(<CreatePostModal onClose={() => {}} />);
  expect(screen.getByRole("button", { name: "Or write a text post" })).toBeTruthy();
  expect(screen.queryByLabelText("Caption")).toBeNull();
});

it("publishes with Ctrl+Enter while preserving Enter and composition for editing", async () => {
  createPost.mockResolvedValue({ id: 8 });
  render(<CreatePostModal initialCaption="Hello 🦋" onClose={() => {}} />);
  const caption = screen.getByLabelText("Caption");
  fireEvent.keyDown(caption, { key: "Enter" });
  fireEvent.keyDown(caption, { key: "Enter", ctrlKey: true, isComposing: true });
  expect(createPost).not.toHaveBeenCalled();
  fireEvent.keyDown(caption, { key: "Enter", ctrlKey: true });
  await waitFor(() => expect(createPost).toHaveBeenCalledTimes(1));
  expect(createPost.mock.calls[0][1]).toBe("Hello 🦋");
});
