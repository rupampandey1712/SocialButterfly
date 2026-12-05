import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import PrivacyControls, { ExternalMediaNotice } from "./PrivacyControls";
import { savePrivacy } from "../../utils/privacy";
import CommentGif from "../post/CommentGif";
import GifPicker from "../attachments/GifPicker";
import axios from "axios";

const state = vi.hoisted(() => ({ minor: false }));
vi.mock("./PrivacyProvider", () => ({ usePrivacyConfig: () => ({ loaded: true, isMinor: state.minor }) }));
vi.mock("axios", () => ({ default: { get: vi.fn() } }));
beforeEach(() => { localStorage.clear(); state.minor = false; axios.get.mockReset(); });
afterEach(cleanup);

it("offers equally visible rejection and acceptance and keeps external embeds unloaded before consent", () => {
  render(<MemoryRouter><PrivacyControls /><CommentGif gifId="testgif" /></MemoryRouter>);
  expect(screen.queryByTitle("GIF comment")).toBeNull();
  expect(screen.getByRole("button", { name: "Reject optional" })).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Reject optional" }));
  expect(screen.queryByRole("region", { name: "Cookie and external media choices" })).toBeNull();
  expect(screen.queryByTitle("GIF comment")).toBeNull();
  act(() => savePrivacy(true));
  expect(screen.getByTitle("GIF comment").getAttribute("src")).toBe("https://giphy.com/embed/testgif");
  act(() => savePrivacy(false));
  expect(screen.queryByTitle("GIF comment")).toBeNull();
});

it("can reopen choices and withdraw optional content with keyboard-accessible controls", () => {
  savePrivacy(true);
  render(<MemoryRouter><PrivacyControls /><ExternalMediaNotice><iframe title="External map" src="https://maps.example.test/" /></ExternalMediaNotice></MemoryRouter>);
  expect(screen.getByTitle("External map")).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Open privacy choices" }));
  expect(screen.getByRole("dialog", { name: "Privacy choices" })).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Reject optional" }));
  expect(screen.queryByTitle("External map")).toBeNull();
});

it("blocks remote GIF requests for minors even when a browser previously accepted optional content", () => {
  savePrivacy(true); state.minor = true;
  render(<MemoryRouter><CommentGif gifId="testgif" /><GifPicker onClose={vi.fn()} onUpload={vi.fn()} onSelect={vi.fn()} /></MemoryRouter>);
  expect(screen.queryByTitle("GIF comment")).toBeNull();
  expect(axios.get).not.toHaveBeenCalled();
  expect(screen.getByRole("button", { name: "Upload your own GIF" })).toBeTruthy();
});

it("does not fetch the GIF library until the visitor opts in", () => {
  render(<MemoryRouter><GifPicker onClose={vi.fn()} onUpload={vi.fn()} onSelect={vi.fn()} /></MemoryRouter>);
  expect(axios.get).not.toHaveBeenCalled();
  expect(screen.getByText(/Loading GIPHY search/)).toBeTruthy();
});
