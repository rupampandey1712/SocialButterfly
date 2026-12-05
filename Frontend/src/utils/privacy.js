import { useSyncExternalStore } from "react";

export const POLICY_VERSION = "2026-11-27";
const key = "sb:privacy-preferences";
const event = "privacy:changed";
const empty = Object.freeze({ version: POLICY_VERSION, externalMedia: false, decided: false });
let cachedRaw;
let cached = empty;
export function readPrivacy() {
  let raw;
  try { raw = localStorage.getItem(key); } catch { return cached; }
  if (raw === cachedRaw) return cached;
  cachedRaw = raw;
  try {
    const value = JSON.parse(raw);
    cached = value?.version === POLICY_VERSION ? { ...empty, externalMedia: value.externalMedia === true, decided: true, updatedAt: value.updatedAt } : empty;
  } catch { cached = empty; }
  return cached;
}
export function savePrivacy(externalMedia) {
  cached = { version: POLICY_VERSION, externalMedia: externalMedia === true, decided: true, updatedAt: new Date().toISOString() };
  try { cachedRaw = JSON.stringify(cached); localStorage.setItem(key, cachedRaw); } catch { /* Keep this tab's choice when storage is unavailable. */ }
  window.dispatchEvent(new Event(event));
}
function subscribe(callback) {
  window.addEventListener(event, callback);
  window.addEventListener("storage", callback);
  return () => { window.removeEventListener(event, callback); window.removeEventListener("storage", callback); };
}
export const usePrivacy = () => useSyncExternalStore(subscribe, readPrivacy, () => empty);
export const openPrivacyPreferences = () => window.dispatchEvent(new Event("privacy:open"));
