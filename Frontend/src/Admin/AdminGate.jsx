import { useEffect, useState } from "react";
import { Navigate, useLocation } from "react-router-dom";
import axios from "axios";
import { getApiUrl } from "../utils/api";
import { startSession, clearSession } from "../utils/session";
import AdminMfaSetup from "./AdminMfaSetup";

function accessFor(data) {
  if (!data?.authenticated) return "anonymous";
  if (data.role !== "Admin") return "user";
  // The server treats an administrator without two-factor authentication as a regular member.
  return data.adminMfaRequired ? "mfa" : "allowed";
}

/** Cached profile fields never authorize an admin page, including direct URL visits. */
export default function AdminGate({ children }) {
  const location = useLocation();
  const [access, setAccess] = useState({ path: null, state: "checking" });
  const [check, setCheck] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    axios.get(getApiUrl("/api/Account/session"), { signal: controller.signal }).then(({ data }) => {
      if (controller.signal.aborted) return;
      if (data?.authenticated) startSession(data); else clearSession();
      setAccess({ path: location.pathname, state: accessFor(data) });
    }).catch(() => { if (!controller.signal.aborted) setAccess({ path: location.pathname, state: "error" }); });
    return () => controller.abort();
  }, [location.pathname, check]);
  if (access.path !== location.pathname || access.state === "checking") return <p role="status">Checking account access…</p>;
  if (access.state === "anonymous") return <Navigate to="/login" replace />;
  if (access.state === "user") return <Navigate to="/" replace />;
  if (access.state === "error") return <p role="alert">Couldn’t verify account access. Reload to try again.</p>;
  if (access.state === "mfa") {
    const recheck = () => {
      setAccess((current) => ({ ...current, state: "checking" }));
      setCheck((n) => n + 1);
    };
    return <AdminMfaSetup onContinue={recheck} />;
  }
  return children;
}
