import type { Theme } from '../hooks/useTheme';

/** Cards and forms on pages. */
export function getFormClasses(isDark: boolean) {
  return {
    card: `rounded-2xl border p-5 shadow-sm ${isDark ? 'border-slate-800 bg-slate-900' : 'border-slate-200 bg-white'}`,
    title: isDark ? 'text-white' : 'text-slate-900',
    text: isDark ? 'text-slate-300' : 'text-slate-600',
    muted: isDark ? 'text-slate-400' : 'text-slate-500',
    label: `mb-2 block text-sm font-medium ${isDark ? 'text-slate-300' : 'text-slate-700'}`,
    input: `w-full rounded-xl border px-4 py-3 text-sm outline-none transition focus:border-brand-500 focus:ring-2 focus:ring-brand-500/30 ${
      isDark ? 'border-slate-700 bg-slate-800 text-white' : 'border-slate-200 bg-white text-slate-900'
    }`,
    primaryButton: 'rounded-2xl voyra-gradient px-4 py-3 text-sm font-semibold text-white transition enabled:hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-50',
    secondaryButton: `rounded-2xl border px-4 py-3 text-sm font-semibold transition disabled:cursor-not-allowed disabled:opacity-50 ${
      isDark
        ? 'border-slate-700 bg-slate-800 text-slate-100 hover:border-brand-400 hover:text-brand-300'
        : 'border-slate-200 bg-white text-slate-800 hover:border-brand-400 hover:text-brand-700'
    }`,
    dangerButton: `rounded-2xl border px-4 py-3 text-sm font-semibold transition disabled:cursor-not-allowed disabled:opacity-50 ${
      isDark
        ? 'border-rose-500/30 bg-rose-500/10 text-rose-200 hover:bg-rose-500/20'
        : 'border-rose-200 bg-rose-50 text-rose-700 hover:bg-rose-100'
    }`,
    link: `font-semibold underline ${isDark ? 'text-brand-300' : 'text-brand-700'}`,
    error: `text-sm font-medium ${isDark ? 'text-rose-300' : 'text-rose-700'}`,
    success: `text-sm font-medium ${isDark ? 'text-emerald-300' : 'text-emerald-700'}`,
    badge: `shrink-0 rounded-full border px-2 py-1 text-[10px] font-semibold ${
      isDark ? 'border-brand-500/30 bg-brand-500/10 text-brand-300' : 'border-brand-200 bg-brand-50 text-brand-700'
    }`,
  };
}

/** Something the user should know or do, inside a card or between cards. */
export function getNoticeClasses(isDark: boolean) {
  return `rounded-xl border p-4 text-sm leading-6 ${isDark ? 'border-brand-500/30 bg-brand-500/10 text-slate-200' : 'border-brand-200 bg-brand-50 text-slate-700'}`;
}

export function getThemeClasses(theme: Theme) {
  const isDark = theme === 'dark';

  return {
    shell: isDark ? 'bg-[#1B1F23] text-[#F1F3F5]' : 'bg-[#FAF8F5] text-[#2B3036]',
    sidebar: isDark
      ? 'border-[#2F363E] bg-[#232930]/95 text-[#F1F3F5]'
      : 'border-[#EDE7DF] bg-white/95 text-[#2B3036]',
    border: isDark ? 'border-[#2F363E]' : 'border-[#EDE7DF]',
    subtleText: isDark ? 'text-[#9AA3AD]' : 'text-[#6B737C]',
    iconTile: isDark ? 'bg-[#2F363E] text-brand-300' : 'bg-[#FAF8F5] text-brand-600',
    secondaryButton: isDark
      ? 'border-[#3B434C] bg-[#2F363E] text-[#F1F3F5] hover:border-brand-400 hover:text-brand-300'
      : 'border-[#EDE7DF] bg-white text-[#2B3036] hover:border-brand-500 hover:text-brand-700',
    navLink: isDark
      ? 'text-[#D4D9DE] hover:border-brand-500/40 hover:bg-brand-500/10 hover:text-white aria-[current=page]:border-brand-500 aria-[current=page]:bg-brand-500/15 aria-[current=page]:text-brand-300'
      : 'text-[#6B737C] hover:border-brand-300 hover:bg-brand-50 hover:text-[#2B3036] aria-[current=page]:border-brand-500 aria-[current=page]:bg-brand-50 aria-[current=page]:text-brand-700',
    ghostButton: isDark
      ? 'border-[#3B434C] bg-[#232930] text-[#F1F3F5] hover:border-brand-400'
      : 'border-[#EDE7DF] bg-[#FAF8F5] text-[#2B3036] hover:border-brand-400',
    userPanel: isDark ? 'border-brand-500/30 bg-brand-500/10' : 'border-brand-200 bg-brand-50',
    logoutButton: isDark
      ? 'border-rose-500/30 bg-rose-500/10 text-rose-200 hover:bg-rose-500/20'
      : 'border-rose-200 bg-rose-50 text-rose-700 hover:bg-rose-100',
    headerBg: isDark ? 'border-[#2F363E] bg-[#1B1F23]/80' : 'border-[#EDE7DF] bg-[#FAF8F5]/80',
  };
}