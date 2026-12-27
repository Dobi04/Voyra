import { startGoogleSignIn } from '../../../api/google';
import GoogleButton from '../../../components/GoogleButton';
import { useGoogleEnabled } from '../../../hooks/useGoogleEnabled';

/** The same button for logging in and registering: Google shows which of the two it is. Hidden when not configured. */
export default function GoogleSignInSection({ isDark }: { isDark: boolean }) {
  const isEnabled = useGoogleEnabled();
  if (!isEnabled) return null;

  const lineClasses = `h-px flex-1 ${isDark ? 'bg-[#3B434C]' : 'bg-[#EDE7DF]'}`;

  return (
    <div className="mt-5">
      <div className="mb-5 flex items-center gap-3">
        <span className={lineClasses} />
        <span className={`text-xs ${isDark ? 'text-[#9AA3AD]' : 'text-[#6B737C]'}`}>or</span>
        <span className={lineClasses} />
      </div>
      <GoogleButton
        isDark={isDark}
        label="Continue with Google"
        onStart={() => startGoogleSignIn(`${window.location.pathname}${window.location.search}`)}
      />
    </div>
  );
}
