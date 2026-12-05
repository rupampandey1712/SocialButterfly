import { afterEach, expect, it, vi } from "vitest";
import { getExternalPostLinks, getPostShareData, getPostUrl, makePostLinkFile, sharePostNearby, sharePostToDevice } from "./sharing";
vi.mock("../components/toast/Toaster", () => ({ showToast: vi.fn() }));
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); });
const post = { id: 42, user: { name: "Ava" } };
const readFile = (file) => new Promise((resolve, reject) => { const reader = new FileReader(); reader.onload = () => resolve(reader.result); reader.onerror = reject; reader.readAsText(file); });

it("encodes emoji, newlines and query characters without injecting mail headers or parameters", () => {
  const links = getExternalPostLinks({ ...post, user: { name: "Ava\r\nBcc: nobody@example.test" } }, "Look 🦋 & enjoy?\nsubject=hello");
  const whatsapp = new URL(links.whatsapp);
  expect(whatsapp.origin).toBe("https://wa.me");
  expect([...whatsapp.searchParams.keys()]).toEqual(["text"]);
  expect(whatsapp.searchParams.get("text")).toBe(`Look 🦋 & enjoy?\nsubject=hello\n\n${window.location.origin}/p/42`);
  const email = new URL(links.email);
  expect([...email.searchParams.keys()]).toEqual(["subject", "body"]);
  expect(email.searchParams.get("subject")).not.toMatch(/[\r\n]/);
  expect(email.searchParams.get("body")).toBe(whatsapp.searchParams.get("text"));
});

it("handles malformed or truncated Unicode and rejects invalid post identities", () => {
  expect(() => getExternalPostLinks({ ...post, user: { name: "x".repeat(79) + "🦋" } }, "hello\ud800")).not.toThrow();
  for (const id of [0, -1, undefined, "42?redirect=https://attacker.example", "NaN"]) expect(() => getPostUrl(id)).toThrow();
  expect(getPostUrl("42")).toBe(`${window.location.origin}/p/42`);
});

it("passes only the post link and note to the native share sheet", async () => {
  const share = vi.fn().mockResolvedValue(undefined);
  vi.stubGlobal("navigator", { share });
  await sharePostToDevice(post, "Look 🦋");
  expect(share).toHaveBeenCalledWith(getPostShareData(post, "Look 🦋"));
});

it("creates a portable plain-text link file for Bluetooth/nearby sharing", async () => {
  const file = makePostLinkFile(post, "Look 🦋");
  expect(file.name).toBe("socialbutterfly-post-42.txt"); expect(file.type).toBe("text/plain");
  expect(await readFile(file)).toContain(`Look 🦋\n\n${window.location.origin}/p/42`);
  const share = vi.fn().mockResolvedValue(undefined);
  vi.stubGlobal("navigator", { share, canShare: vi.fn(() => true) });
  expect(await sharePostNearby(post, "Look 🦋")).toBe("device");
  const payload = share.mock.calls[0][0];
  expect(payload.files[0].name).toBe(file.name);
  expect(await readFile(payload.files[0])).toBe(await readFile(file));
});

it("downloads a link file when native file sharing is unavailable and revokes its temporary URL", async () => {
  vi.useFakeTimers();
  try {
    const revoke = vi.fn();
    vi.stubGlobal("navigator", {});
    vi.stubGlobal("URL", Object.assign(class extends URL {}, { createObjectURL: vi.fn(() => "blob:post-link"), revokeObjectURL: revoke }));
    const click = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function () {
      expect(this.download).toBe("socialbutterfly-post-42.txt"); expect(this.href).toBe("blob:post-link");
    });
    expect(await sharePostNearby(post)).toBe("download"); expect(click).toHaveBeenCalledTimes(1);
    expect(document.querySelector('a[download]')).toBeNull();
    await vi.advanceTimersByTimeAsync(30000); expect(revoke).toHaveBeenCalledWith("blob:post-link");
  } finally { vi.useRealTimers(); }
});

it("does not download or retry when the user cancels a native share", async () => {
  const cancel = new DOMException("Canceled", "AbortError");
  const share = vi.fn().mockRejectedValue(cancel);
  vi.stubGlobal("navigator", { share, canShare: () => true });
  await expect(sharePostNearby(post)).rejects.toBe(cancel);
  expect(share).toHaveBeenCalledTimes(1);
});
