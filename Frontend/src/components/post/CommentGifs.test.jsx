import { savePrivacy } from "../../utils/privacy";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import axios from "axios";
import PostCard from "./PostCard";
import PostDetail from "./PostDetail";

vi.mock("../privacy/PrivacyProvider", () => ({ usePrivacyConfig: () => ({ loaded: true, isMinor: false }) }));
vi.mock("axios", () => ({ default: { get: vi.fn(), post: vi.fn(), delete: vi.fn() } }));
vi.mock("../../utils/session", () => ({ getCurrentUser: () => ({ id: 1, name: "Ava" }) }));
vi.mock("../toast/Toaster", () => ({ showToast: vi.fn() }));
vi.mock("./PostMedia", () => ({ default: () => null }));

const post = { id: 42, description: "A post", createdAt: "2026-11-04T12:00:00Z", commentCount: 0, likeCount: 0, user: { id: 2, name: "Leo" } };
const result = (id, title = "Happy reaction") => ({ id, title, images: { fixed_width: { url: `https://media.giphy.com/media/${id}/200w.gif?cid=preserved`, width: "200", height: "150" } } });
const response = (data, total = data.length) => ({ ok: true, json: async () => ({ data, pagination: { count: data.length, total_count: total } }) });
const created = { id: 5, postId: 42, gifId: "happy1", text: "", createdAt: "2026-11-04T12:01:00Z", user: { id: 1, name: "Ava" } };

beforeEach(() => { savePrivacy(true); });
beforeEach(() => {
  axios.get.mockReset(); axios.post.mockReset();
  axios.get.mockImplementation((url) => Promise.resolve({ data: url.endsWith("/config") ? { enabled: true, apiKey: "simulation-only" } : [] }));
  axios.delete.mockResolvedValue({});
  vi.stubGlobal("fetch", vi.fn(async () => response([result("happy1")])));
  Object.defineProperty(URL, "createObjectURL", { configurable: true, value: vi.fn(() => "blob:gif") });
  Object.defineProperty(URL, "revokeObjectURL", { configurable: true, value: vi.fn() });
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it("searches a GIF, previews it without posting, then publishes a GIF-only comment in the feed", async () => {
  axios.post.mockResolvedValue({ data: created });
  const update = vi.fn();
  render(<MemoryRouter><PostCard post={post} onUpdate={update} /></MemoryRouter>);
  fireEvent.click(screen.getByRole("button", { name: "Search GIFs" }));
  await screen.findByRole("button", { name: "Select Happy reaction" });
  fireEvent.change(screen.getByRole("searchbox", { name: "Search GIFs" }), { target: { value: "happy & excited" } });
  await waitFor(() => expect(fetch.mock.calls.some(([url]) => new URL(url).searchParams.get("q") === "happy & excited")).toBe(true));
  fireEvent.click(await screen.findByRole("button", { name: "Select Happy reaction" }));
  await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  expect(axios.post).not.toHaveBeenCalled();
  expect(screen.getByRole("button", { name: "Remove GIF" })).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Post" }));
  await waitFor(() => expect(axios.post).toHaveBeenCalledWith("/api/Comment", { postId: 42, userId: 1, text: "", gifId: "happy1" }));
  expect(await screen.findByTitle("GIF comment")).toBeTruthy();
  expect(screen.getByTitle("GIF comment").getAttribute("src")).toBe("https://giphy.com/embed/happy1");
  expect(update).toHaveBeenCalledWith(expect.objectContaining({ commentCount: 1 }));
  expect(screen.queryByRole("button", { name: "Remove GIF" })).toBeNull();
});

it("renders saved GIF comments in post details and preserves a selected GIF after a failed post", async () => {
  axios.get.mockImplementation((url) => Promise.resolve({ data: url.endsWith("/config") ? { enabled: true, apiKey: "simulation-only" } : [created] }));
  axios.post.mockRejectedValueOnce(new Error("offline")).mockResolvedValue({ data: { ...created, id: 6, text: "So happy!" } });
  render(<MemoryRouter><PostDetail post={{ ...post, commentCount: 1 }} onUpdate={vi.fn()} /></MemoryRouter>);
  expect(await screen.findByTitle("GIF comment")).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Search GIFs" }));
  fireEvent.click(await screen.findByRole("button", { name: "Select Happy reaction" }));
  await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  fireEvent.change(screen.getByLabelText("Add a comment"), { target: { value: "So happy!" } });
  fireEvent.click(screen.getByRole("button", { name: "Post" }));
  await screen.findByRole("alert");
  expect(screen.getByRole("button", { name: "Remove GIF" })).toBeTruthy();
  expect(screen.getByLabelText("Add a comment").value).toBe("So happy!");
  fireEvent.click(screen.getByRole("button", { name: "Post" }));
  await waitFor(() => expect(screen.getAllByTitle("GIF comment")).toHaveLength(2));
  expect(axios.post.mock.calls[0][1]).toEqual(axios.post.mock.calls[1][1]);
  expect(axios.post.mock.calls.every(([url]) => url === "/api/Comment")).toBe(true);
});

it("keeps device GIF uploads available when the library has no configured key", async () => {
  axios.get.mockResolvedValue({ data: { enabled: false, apiKey: "" } });
  axios.post.mockImplementation((url) => Promise.resolve({ data: url === "/api/Media" ? { id: "upload", type: "gif", url: "/api/Media/upload", name: "hello.gif" } : { ...created, gifId: null } }));
  const { container } = render(<MemoryRouter><PostCard post={post} onUpdate={vi.fn()} /></MemoryRouter>);
  fireEvent.click(screen.getByRole("button", { name: "Search GIFs" }));
  expect(await screen.findByRole("alert")).toBeTruthy();
  expect(fetch).not.toHaveBeenCalled();
  const fileInput = container.querySelector('input[accept="image/gif,.gif"]');
  const choose = vi.spyOn(fileInput, "click");
  fireEvent.click(screen.getByRole("button", { name: "Upload your own GIF" }));
  expect(choose).toHaveBeenCalled();
  fireEvent.change(fileInput, { target: { files: [new File(["GIF89a"], "hello.gif", { type: "image/gif" })] } });
  await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  expect(screen.getByRole("button", { name: "Remove attachment" })).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Post" }));
  await waitFor(() => expect(axios.post).toHaveBeenCalledWith("/api/Comment", { postId: 42, userId: 1, text: "", attachmentId: "upload" }));
});

it("removes a selected library GIF without publishing a comment", async () => {
  render(<MemoryRouter><PostCard post={post} onUpdate={vi.fn()} /></MemoryRouter>);
  fireEvent.click(screen.getByRole("button", { name: "Search GIFs" }));
  fireEvent.click(await screen.findByRole("button", { name: "Select Happy reaction" }));
  await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  fireEvent.click(screen.getByRole("button", { name: "Remove GIF" }));
  expect(screen.getByRole("button", { name: "Post" }).disabled).toBe(true);
  expect(axios.post).not.toHaveBeenCalled();
});
