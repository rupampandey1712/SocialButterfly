import { showToast } from "../components/toast/Toaster";

const wellFormedText = (value) => Array.from(value, (character) => {
  const code = character.codePointAt(0);
  return code >= 0xd800 && code <= 0xdfff ? "\ufffd" : character;
}).join("");

export function getPostUrl(postId) {
  if (!/^\d+$/.test(String(postId)) || !Number.isSafeInteger(Number(postId)) || Number(postId) <= 0) throw new Error("This post link is unavailable.");
  return `${window.location.origin}/p/${Number(postId)}`;
}

export function getPostShareData(post, note = "") {
  const author = typeof post.user?.name === "string" ? post.user.name.replace(/[\u0000-\u001f\u007f]+/g, " ").trim().slice(0, 80) : "";
  return {
    title: author ? `${wellFormedText(author)}'s post on SocialButterfly` : "A post on SocialButterfly",
    text: wellFormedText(note.trim()) || "Take a look at this post on SocialButterfly.",
    url: getPostUrl(post.id),
  };
}

export function getExternalPostLinks(post, note = "") {
  const data = getPostShareData(post, note);
  const body = `${data.text}\n\n${data.url}`;
  return {
    whatsapp: `https://wa.me/?text=${encodeURIComponent(body)}`,
    email: `mailto:?subject=${encodeURIComponent(data.title)}&body=${encodeURIComponent(body)}`,
  };
}

export function supportsDeviceSharing() {
  return window.isSecureContext !== false && typeof navigator.share === "function";
}

export async function sharePostToDevice(post, note = "") {
  if (!supportsDeviceSharing()) throw new Error("Your browser doesn't offer device sharing. Use WhatsApp, email or copy the link.");
  // Invoke synchronously from the click, before any await consumes user activation.
  await navigator.share(getPostShareData(post, note));
}

export function makePostLinkFile(post, note = "") {
  const data = getPostShareData(post, note);
  return new File([`${data.title}\n\n${data.text}\n\n${data.url}\n`], `socialbutterfly-post-${Number(post.id)}.txt`, { type: "text/plain" });
}

function downloadLinkFile(file) {
  const url = URL.createObjectURL(file);
  const link = document.createElement("a");
  link.href = url; link.download = file.name;
  document.body.append(link);
  try { link.click(); } finally { link.remove(); window.setTimeout(() => URL.revokeObjectURL(url), 30000); }
}

export function savePostLinkFile(post, note = "") {
  downloadLinkFile(makePostLinkFile(post, note));
}

export async function sharePostNearby(post, note = "") {
  const file = makePostLinkFile(post, note);
  let canShareFile = false;
  if (supportsDeviceSharing() && typeof navigator.canShare === "function") {
    try { canShareFile = navigator.canShare({ files: [file] }); } catch { /* Offer a real file download instead. */ }
  }
  if (canShareFile) {
    await navigator.share({ title: getPostShareData(post, note).title, files: [file] });
    return "device";
  }
  downloadLinkFile(file);
  return "download";
}

export function isLocalPostLink() {
  return ["localhost", "127.0.0.1", "[::1]", "::1"].includes(window.location.hostname);
}

export function copyPostLink(postId) {
  const url = getPostUrl(postId);
  if (!navigator.clipboard) { showToast(url); return; }
  navigator.clipboard.writeText(url).then(
    () => showToast("Link copied to clipboard"),
    () => showToast(url),
  );
}
