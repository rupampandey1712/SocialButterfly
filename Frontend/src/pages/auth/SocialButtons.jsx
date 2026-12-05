import { useEffect, useState } from "react";
import { Apple, Facebook, GitHub, Google } from "@mui/icons-material";
import { fetchProviders, startSocialSignIn } from "../../utils/social";

const icons = { Google: <Google />, GitHub: <GitHub />, Facebook: <Facebook />, Apple: <Apple /> };

/**
 * "Continue with ..." buttons for the providers the server has credentials for. Renders nothing
 * until at least one is configured, so the auth pages look unchanged without provider keys.
 */
export default function SocialButtons({ verb = "Continue", returnUrl = "/", divider = "top" }) {
  const [providers, setProviders] = useState([]);
  const [starting, setStarting] = useState(null);

  useEffect(() => {
    let active = true;
    fetchProviders().then((list) => { if (active) setProviders(list); });
    return () => { active = false; };
  }, []);

  if (providers.length === 0) return null;

  return (
    <div className="authSocial">
      {divider === "top" && <div className="authDivider">OR</div>}
      {providers.map((provider) => (
        <button
          key={provider.id}
          type="button"
          className={`authSocialButton is${provider.id}`}
          disabled={starting !== null}
          aria-busy={starting === provider.id}
          onClick={() => { setStarting(provider.id); startSocialSignIn(provider.id, returnUrl); }}
        >
          {icons[provider.id]}
          <span>{verb} with {provider.name}</span>
        </button>
      ))}
      {divider === "bottom" && <div className="authDivider">OR</div>}
    </div>
  );
}
