import axios from "axios";
import { getApiUrl } from "./api";

/** Administrator moderation API. Every call is checked server-side against the current admin role. */
export const fetchModerationSummary = async () => (await axios.get(getApiUrl("/api/Moderation/summary"))).data;

export const fetchReports = async (status = "Open") =>
  (await axios.get(getApiUrl(`/api/Moderation/reports?status=${encodeURIComponent(status)}&take=100`))).data ?? [];

export const resolveReport = async (id, action, note) =>
  (await axios.post(getApiUrl(`/api/Moderation/reports/${id}/resolve`), { action, note: note?.trim() || null })).data;

export const fetchAdminUsers = async ({ q = "", filter = "all" } = {}) =>
  (await axios.get(getApiUrl(`/api/Moderation/users?q=${encodeURIComponent(q)}&filter=${encodeURIComponent(filter)}&take=100`))).data ?? [];

export const fetchAdminUser = async (id) => (await axios.get(getApiUrl(`/api/Moderation/users/${id}`))).data;

export const setSuspended = async (id, suspended, note) =>
  axios.post(getApiUrl(`/api/Moderation/users/${id}/${suspended ? "suspend" : "unsuspend"}`), { note: note?.trim() || null });

export const setPostHidden = async (id, hidden, note) =>
  axios.post(getApiUrl(`/api/Moderation/posts/${id}/${hidden ? "hide" : "restore"}`), { note: note?.trim() || null });

export const fetchModerationHistory = async () => (await axios.get(getApiUrl("/api/Moderation/history?take=20"))).data ?? [];

export const REASON_LABELS = {
  Spam: "Spam", Harassment: "Harassment", Hate: "Hate speech", Nudity: "Nudity", Violence: "Violence",
  SelfHarm: "Self-harm", Copyright: "Copyright", Impersonation: "Impersonation", Scam: "Fraud", Other: "Other",
};

export const ACTION_LABELS = {
  RemovePost: "Removed post", RestorePost: "Restored post", RemoveComment: "Removed comment", RestoreComment: "Restored comment",
  DeleteMessage: "Deleted message", Suspend: "Suspended account", Unsuspend: "Lifted suspension", DismissReport: "Dismissed report",
};
