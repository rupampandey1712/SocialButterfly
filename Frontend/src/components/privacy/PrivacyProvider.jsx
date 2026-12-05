import { createContext, useContext, useEffect, useState } from "react";
import axios from "axios";
import { useLocation } from "react-router-dom";
import { getApiUrl } from "../../utils/api";
import { POLICY_VERSION } from "../../utils/privacy";

const defaults = { policyVersion: POLICY_VERSION, jurisdiction: "India", minimumAge: 13, guardianVerificationEnabled: false, isMinor: false, loaded: false };
const PrivacyContext = createContext(defaults);
export const usePrivacyConfig = () => useContext(PrivacyContext);
export default function PrivacyProvider({ children }) {
  const [config, setConfig] = useState(defaults);
  const location = useLocation();
  const accountId = sessionStorage.getItem("Id") || "";
  useEffect(() => {
    const request = new AbortController();
    axios.get(getApiUrl("/api/privacy/config"), { signal: request.signal }).then(({ data }) => setConfig({ ...defaults, ...data, loaded: true, accountId })).catch(() => {});
    return () => request.abort();
  }, [location.pathname, accountId]);
  return <PrivacyContext.Provider value={config.accountId === accountId ? config : defaults}>{children}</PrivacyContext.Provider>;
}
