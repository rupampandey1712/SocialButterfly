import axios from "axios";
import { getApiUrl } from "./api";

export async function fetchAgentWorkflows(signal) {
  return (await axios.get(getApiUrl("/api/GenAi/workflows"), { signal })).data;
}

export async function runAgentWorkflow(request, signal) {
  return (await axios.post(getApiUrl("/api/GenAi/workflows"), request, { signal, timeout: 190000 })).data;
}
