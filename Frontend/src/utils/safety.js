import axios from "axios";
import { getApiUrl } from "./api";

/** Report reasons, in the order the dialog offers them. Keys match the API. */
export const REPORT_REASONS = [
  { key: "Spam", label: "Spam or scam links" },
  { key: "Harassment", label: "Harassment or bullying" },
  { key: "Hate", label: "Hate speech or symbols" },
  { key: "Nudity", label: "Nudity or sexual content" },
  { key: "Violence", label: "Violence or threats" },
  { key: "SelfHarm", label: "Suicide or self-harm" },
  { key: "Copyright", label: "Copyright or intellectual property" },
  { key: "Impersonation", label: "Pretending to be someone else" },
  { key: "Scam", label: "Fraud or selling illegal goods" },
  { key: "Other", label: "Something else" },
];

export const BLOCKS_CHANGED_EVENT = "safety:blocks-changed";

export async function reportContent({ targetType, targetId, reason, details }) {
  const { data } = await axios.post(getApiUrl("/api/Reports"), { targetType, targetId, reason, details: details?.trim() || null });
  return data;
}

export async function blockUser(userId) {
  await axios.post(getApiUrl(`/api/Blocks/${userId}`));
  window.dispatchEvent(new Event(BLOCKS_CHANGED_EVENT));
}

export async function unblockUser(userId) {
  await axios.delete(getApiUrl(`/api/Blocks/${userId}`));
  window.dispatchEvent(new Event(BLOCKS_CHANGED_EVENT));
}

export async function fetchBlockedUsers() {
  const { data } = await axios.get(getApiUrl("/api/Blocks"));
  return Array.isArray(data) ? data : [];
}
