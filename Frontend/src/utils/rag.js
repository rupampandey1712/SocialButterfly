import axios from "axios";
import { getApiUrl } from "./api";

export async function fetchRagStatus(signal) {
  return (await axios.get(getApiUrl("/api/Rag/status"), { signal, timeout: 15000 })).data;
}
export async function askFeed(question, scope, signal) {
  return (await axios.post(getApiUrl("/api/Rag/ask"), { question, scope }, { signal, timeout: 240000 })).data;
}
