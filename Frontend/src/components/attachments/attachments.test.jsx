import { act, cleanup, render, renderHook, screen } from "@testing-library/react";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import axios from "axios";
import useAttachment, { messagePreview } from "./useAttachment";
import AttachmentMedia from "./AttachmentMedia";

vi.mock("axios", () => ({ default: { post: vi.fn(), delete: vi.fn() } }));
vi.mock("../toast/Toaster", () => ({ showToast: vi.fn() }));
beforeEach(() => {
  Object.defineProperty(URL, "createObjectURL", { configurable: true, value: vi.fn(() => "blob:preview") });
  Object.defineProperty(URL, "revokeObjectURL", { configurable: true, value: vi.fn() });
  axios.post.mockReset(); axios.delete.mockResolvedValue({});
});
afterEach(cleanup);

it("previews before upload, reuses uploaded files on retry, and releases previews after sending", async () => {
  const asset = { id: "asset", url: "/api/Media/asset", type: "gif", name: "hello.gif" };
  axios.post.mockResolvedValue({ data: asset });
  const { result } = renderHook(() => useAttachment());
  act(() => result.current.select(new File(["GIF89a"], "hello.gif", { type: "image/gif" })));
  expect(result.current.preview.type).toBe("gif");
  expect(axios.post).not.toHaveBeenCalled();
  await act(async () => { expect(await result.current.upload()).toEqual(asset); });
  await act(async () => { expect(await result.current.upload()).toEqual(asset); });
  expect(axios.post).toHaveBeenCalledTimes(1);
  expect(axios.post.mock.calls[0][1].get("file").name).toBe("hello.gif");
  act(() => result.current.clear());
  expect(result.current.file).toBeNull();
  expect(URL.revokeObjectURL).toHaveBeenCalledWith("blob:preview");
  expect(axios.delete).not.toHaveBeenCalled(); // Sending must not remove linked media.
});

it("keeps a failed upload available for retry and rejects unsupported/oversized files", async () => {
  axios.post.mockRejectedValueOnce(new Error("offline")).mockResolvedValue({ data: { id: "asset" } });
  const { result } = renderHook(() => useAttachment());
  act(() => result.current.select(new File(["<svg/>"], "bad.svg", { type: "image/svg+xml" })));
  expect(result.current.file).toBeNull();
  const large = new File(["image"], "big.png", { type: "image/png" });
  Object.defineProperty(large, "size", { value: 51 * 1024 * 1024 });
  act(() => result.current.select(large));
  expect(result.current.file).toBeNull();
  act(() => result.current.select(new File(["wav"], "voice.wav", { type: "audio/wav" })));
  await act(async () => { await expect(result.current.upload()).rejects.toThrow("offline"); });
  expect(result.current.file.name).toBe("voice.wav");
  await act(async () => { await result.current.upload(); });
  expect(axios.post).toHaveBeenCalledTimes(2);
});

it("renders native GIF, video and audio players and readable inbox previews", () => {
  const { rerender, container } = render(<AttachmentMedia attachment={{ url: "/gif", type: "gif", name: "hello.gif" }} />);
  expect(screen.getByRole("img").getAttribute("src")).toBe("/gif");
  expect(screen.getByText("GIF")).toBeTruthy();
  rerender(<AttachmentMedia attachment={{ url: "/video", type: "video", name: "clip.mp4" }} />);
  expect(container.querySelector("video").controls).toBe(true);
  rerender(<AttachmentMedia attachment={{ url: "/audio", type: "audio", name: "voice.wav" }} />);
  expect(container.querySelector("audio").controls).toBe(true);
  expect(messagePreview({ content: "", attachment: { type: "audio" } })).toBe("Audio message");
  expect(messagePreview({ content: "Caption", attachment: { type: "image" } })).toBe("Caption");
});
