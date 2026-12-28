import { useEffect, useState } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import AuthModal from '../features/auth/AuthModal';
import Sidebar from './sidebar/Sidebar';
import Header from './Header';
import { useTheme } from '../hooks/useTheme';
import { useAuth } from '../hooks/useAuth';
import { useMfaSetup } from '../hooks/useMfaSetup';
import { useSidebar } from '../hooks/useSidebar';
import { isAllowedBeforeMfaSetup, MFA_SETUP_PATH, saveReturnPath } from '../lib/mfaSetup';
import { refreshSession } from '../lib/session';
import { getThemeClasses } from '../lib/themeClasses';

type AuthMode = 'signin' | 'login';

export type LayoutOutletContext = {
  theme: 'dark' | 'light';
  openAuth: (mode: AuthMode) => void;
};

export default function MainLayout() {
  const { theme, toggleTheme } = useTheme();
  const { username, role, isLogedIn: isLoggedIn, logout } = useAuth();
  const sidebar = useSidebar();

  const [isAuthModalOpen, setIsAuthModalOpen] = useState(false);
  const [authMode, setAuthMode] = useState<AuthMode>('signin');

  const classes = getThemeClasses(theme);

  const mfaSetup = useMfaSetup();
  const mustSetUpMfa = isLoggedIn && mfaSetup.isRequired;
  const { pathname, search } = useLocation();
  const navigate = useNavigate();
  const isRedirected = mustSetUpMfa && !isAllowedBeforeMfaSetup(pathname);

  // Only for convenience: the API refuses all other pages by itself.
  useEffect(() => {
    if (!isRedirected) return;
    saveReturnPath(pathname + search);
    void navigate(MFA_SETUP_PATH, { replace: true });
  }, [isRedirected, pathname, search, navigate]);

  // Another tab can finish the setup.
  useEffect(() => {
    if (!mustSetUpMfa) return;
    const handleFocus = () => void refreshSession();
    window.addEventListener('focus', handleFocus);
    return () => window.removeEventListener('focus', handleFocus);
  }, [mustSetUpMfa]);

  const openAuthModal = (mode: AuthMode) => {
    setAuthMode(mode);
    setIsAuthModalOpen(true);
    sidebar.closeMobile();
  };

  const handleLogout = () => {
    logout();
    sidebar.closeMobile();
  };

  const handleAuthSuccess = async () => {
    await refreshSession();
    setIsAuthModalOpen(false);
  };

  return (
    <>
      <div className={`min-h-screen transition-colors duration-200 ${classes.shell}`}>
        <Sidebar
          classes={classes}
          isDark={theme === 'dark'}
          isMobileOpen={sidebar.isMobileOpen}
          isCollapsed={sidebar.isCollapsed}
          onCloseMobile={sidebar.closeMobile}
          onToggleCollapsed={sidebar.toggleCollapsed}
          isLoggedIn={isLoggedIn}
          username={username}
          role={role}
          mustSetUpMfa={mustSetUpMfa}
          onLogout={handleLogout}
          onOpenAuth={openAuthModal}
        />

        <div className={`min-h-screen transition-[padding] duration-300 ${sidebar.isCollapsed ? 'md:pl-20' : 'md:pl-72'}`}>
          <Header
            classes={classes}
            theme={theme}
            onToggleTheme={toggleTheme}
            onToggleMobileSidebar={sidebar.isMobileOpen ? sidebar.closeMobile : sidebar.openMobile}
            isLoggedIn={isLoggedIn}
            username={username}
            mustSetUpMfa={mustSetUpMfa}
            onOpenAuth={openAuthModal}
            isSidebarCollapsed={sidebar.isCollapsed}
          />

          <main className="mx-auto max-w-6xl px-4 py-6 pb-20 sm:px-6 lg:px-8">
            {isRedirected || (isLoggedIn && !mfaSetup.isKnown)
              ? <p role="status" className="text-sm">Loading...</p>
              : <Outlet context={{ theme, openAuth: openAuthModal } satisfies LayoutOutletContext} />}
          </main>
        </div>
      </div>

      <AuthModal
        isOpen={isAuthModalOpen}
        mode={authMode}
        isDark={theme === 'dark'}
        onClose={() => setIsAuthModalOpen(false)}
        onModeChange={setAuthMode}
        onAuthSuccess={handleAuthSuccess}
      />
    </>
  );
}