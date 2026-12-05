import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import ExplorePosts from "./ExplorePosts";
import { fetchRecommended } from "../../utils/posts";

vi.mock("../../utils/posts", () => ({ fetchRecommended: vi.fn() }));
vi.mock("../../utils/session", () => ({ getCurrentUser: () => ({ id: 2 }) }));
vi.mock("../../components/post/PostModal", () => ({ default: ({ post, onClose, onUpdate }) => <div role="dialog" aria-label="Post"><p>{post.description}</p><button onClick={() => onUpdate({ ...post, likeCount: 3 })}>Like in detail</button><button onClick={onClose}>Close post</button></div> }));
afterEach(cleanup);
beforeEach(() => fetchRecommended.mockReset());

it("opens a recommended media post in the existing detail flow and keeps updates in the gallery", async () => {
  fetchRecommended.mockResolvedValue([{ id: 7, imagePath: "/photo.jpg", description: "A photo from Ava", user: { name: "Ava" }, likeCount: 1 }]);
  render(<ExplorePosts onFindPeople={() => {}} />);
  fireEvent.click(await screen.findByRole("button", { name: "Open post by Ava" }));
  expect(screen.getByRole("dialog", { name: "Post" })).toBeTruthy();
  fireEvent.click(screen.getByText("Like in detail"));
  fireEvent.click(screen.getByText("Close post"));
  expect(screen.queryByRole("dialog")).toBeNull();
  expect(screen.getByRole("button", { name: "Open post by Ava" }).textContent).toContain("3");
  expect(fetchRecommended).toHaveBeenCalledWith(2, 0, 18);
});

it("provides a useful next action when recommendations are empty", async () => {
  fetchRecommended.mockResolvedValue([]);
  const find = vi.fn();
  render(<ExplorePosts onFindPeople={find} />);
  fireEvent.click(await screen.findByRole("button", { name: "Find people" }));
  expect(find).toHaveBeenCalledTimes(1);
  expect(screen.queryByRole("button", { name: "Discover more" })).toBeNull();
});

it("retries failed recommendations without showing a false empty state", async () => {
  fetchRecommended.mockRejectedValueOnce(new Error("offline")).mockResolvedValue([]);
  render(<ExplorePosts onFindPeople={() => {}} />);
  fireEvent.click(await screen.findByRole("button", { name: "Try again" }));
  await waitFor(() => expect(fetchRecommended).toHaveBeenCalledTimes(2));
  expect(await screen.findByRole("button", { name: "Find people" })).toBeTruthy();
});
