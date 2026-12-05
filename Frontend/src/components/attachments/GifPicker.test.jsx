import { savePrivacy } from "../../utils/privacy";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import axios from "axios";
import GifPicker from "./GifPicker";

vi.mock("../privacy/PrivacyProvider", () => ({ usePrivacyConfig: () => ({ loaded: true, isMinor: false }) }));
vi.mock("axios", () => ({ default: { get: vi.fn() } }));
const result = (id, title) => ({ id, title, images: { fixed_width: { url: `https://media.giphy.com/media/${id}/200w.gif`, width: "200", height: "150" } } });
const response = (data, total = data.length) => ({ ok: true, json: async () => ({ data, pagination: { count: data.length, total_count: total } }) });
beforeEach(() => { savePrivacy(true); });
beforeEach(() => axios.get.mockResolvedValue({ data: { enabled: true, apiKey: "simulation-only" } }));
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it("loads additional results and shows a retry after provider rate limiting", async () => {
  vi.stubGlobal("fetch", vi.fn()
    .mockResolvedValueOnce(response([result("one", "First GIF")], 2))
    .mockResolvedValueOnce(response([result("two", "Second GIF")], 2))
    .mockResolvedValueOnce({ ok: false, status: 429 })
    .mockResolvedValueOnce(response([result("retry", "Retry GIF")])));
  render(<GifPicker onClose={vi.fn()} onSelect={vi.fn()} onUpload={vi.fn()} />);
  await screen.findByRole("button", { name: "Select First GIF" });
  fireEvent.click(screen.getByRole("button", { name: "Load more GIFs" }));
  await screen.findByRole("button", { name: "Select Second GIF" });
  expect(new URL(fetch.mock.calls[1][0]).searchParams.get("offset")).toBe("1");
  fireEvent.change(screen.getByRole("searchbox"), { target: { value: "cats" } });
  expect(await screen.findByRole("alert")).toHaveProperty("textContent", expect.stringContaining("busy"));
  fireEvent.click(screen.getByRole("button", { name: "Try again" }));
  await screen.findByRole("button", { name: "Select Retry GIF" });
});

it("ignores a stale search response after the search text changes", async () => {
  let resolveCats;
  vi.stubGlobal("fetch", vi.fn(async (url) => {
    const query = new URL(url).searchParams.get("q");
    if (query === "cats") return new Promise((resolve) => { resolveCats = resolve; });
    return response([result(query === "dogs" ? "dog" : "trend", query === "dogs" ? "Dog GIF" : "Trending GIF")]);
  }));
  render(<GifPicker onClose={vi.fn()} onSelect={vi.fn()} onUpload={vi.fn()} />);
  await screen.findByRole("button", { name: "Select Trending GIF" });
  fireEvent.change(screen.getByRole("searchbox"), { target: { value: "cats" } });
  await waitFor(() => expect(resolveCats).toBeTypeOf("function"));
  fireEvent.change(screen.getByRole("searchbox"), { target: { value: "dogs" } });
  await screen.findByRole("button", { name: "Select Dog GIF" });
  await act(async () => resolveCats(response([result("cat", "Cat GIF")])));
  expect(screen.queryByRole("button", { name: "Select Cat GIF" })).toBeNull();
  expect(screen.getByRole("button", { name: "Select Dog GIF" })).toBeTruthy();
});
