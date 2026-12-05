import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import Feeds from "./Feeds";

vi.mock("../post/allPosts", () => ({ default: ({ mode }) => <output>{mode}</output> }));
vi.mock("../stories/Stories", () => ({ default: () => <section aria-label="Stories" /> }));
vi.mock("../createPost/CreatePostModal", () => ({ default: ({ onClose }) => <div role="dialog" aria-label="Create post"><button onClick={onClose}>Cancel</button></div> }));
afterEach(cleanup);

it("keeps the story rail and feed choices, and opens the real creation flow from New post", () => {
  render(<Feeds />);
  expect(screen.getByLabelText("Stories")).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Latest" }));
  expect(screen.getByRole("status").textContent).toBe("recent");
  fireEvent.click(screen.getByRole("button", { name: "New post" }));
  expect(screen.getByRole("dialog", { name: "Create post" })).toBeTruthy();
  fireEvent.click(screen.getByText("Cancel"));
  expect(screen.queryByRole("dialog")).toBeNull();
});
