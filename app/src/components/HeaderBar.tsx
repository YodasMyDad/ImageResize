import { Monitor, Moon, Settings, Sun, Zap } from 'lucide-react';
import type { ThemePreference } from '../types';

interface HeaderBarProps {
  version: string;
  theme: ThemePreference;
  onThemeChange: (next: ThemePreference) => void;
  onOpenSettings: () => void;
  activeWatchCount: number;
  hasAttentionBadge: boolean;
}

export function HeaderBar({
  version,
  theme,
  onThemeChange,
  onOpenSettings,
  activeWatchCount,
  hasAttentionBadge,
}: HeaderBarProps) {
  return (
    <header className="flex h-12 shrink-0 items-center justify-between border-b border-slate-200/90 bg-white/95 px-4 backdrop-blur dark:border-slate-800/90 dark:bg-[#13161f]/95">
      <div className="flex items-center gap-2.5">
        <div
          className="flex h-7 w-7 items-center justify-center rounded-lg bg-gradient-to-br from-blue-700 via-blue-600 to-sky-500 shadow-xs"
          aria-hidden="true"
        >
          <svg
            viewBox="0 0 24 24"
            className="h-4 w-4 text-white"
            fill="none"
            stroke="currentColor"
            strokeWidth="2.3"
            strokeLinecap="round"
            strokeLinejoin="round"
          >
            <polyline points="4 10 4 4 10 4" />
            <line x1="4" y1="4" x2="10" y2="10" />
            <polyline points="20 14 20 20 14 20" />
            <line x1="20" y1="20" x2="14" y2="14" />
          </svg>
        </div>
        <div className="flex items-baseline gap-2">
          <h1 className="text-sm font-semibold tracking-tight text-slate-900 dark:text-slate-100">
            ImageResize
          </h1>
          <span className="font-mono text-[11px] text-slate-600 dark:text-slate-400">v{version}</span>
        </div>

        {activeWatchCount > 0 && (
          <button
            type="button"
            onClick={onOpenSettings}
            className="hidden items-center gap-1 rounded-full bg-emerald-50 px-2 py-0.5 text-[11px] font-medium text-emerald-700 transition hover:bg-emerald-100 sm:inline-flex dark:bg-emerald-950/60 dark:text-emerald-300"
            title="Watch folders active"
          >
            <Zap className="h-3 w-3" />
            {activeWatchCount} Watch
          </button>
        )}
      </div>

      <div className="flex items-center gap-2">
        <div
          className="inline-flex items-center rounded-lg border border-slate-200 bg-slate-100/80 p-0.5 dark:border-slate-800 dark:bg-slate-900"
          role="group"
          aria-label="Theme preference"
        >
          {(
            [
              { value: 'light', label: 'Light theme', icon: Sun },
              { value: 'dark', label: 'Dark theme', icon: Moon },
              { value: 'system', label: 'System theme', icon: Monitor },
            ] as const
          ).map(({ value, label, icon: Icon }) => {
            const active = theme === value;
            return (
              <button
                key={value}
                type="button"
                aria-label={label}
                aria-pressed={active}
                onClick={() => onThemeChange(value)}
                className={`rounded-md p-1.5 transition ${
                  active
                    ? 'bg-white text-blue-600 shadow-2xs dark:bg-slate-800 dark:text-blue-400'
                    : 'text-slate-600 hover:text-slate-900 dark:text-slate-400 dark:hover:text-slate-200'
                }`}
              >
                <Icon className="h-3.5 w-3.5" />
              </button>
            );
          })}
        </div>

        <button
          type="button"
          onClick={onOpenSettings}
          aria-label="Open settings"
          className="relative inline-flex h-8 w-8 items-center justify-center rounded-lg border border-slate-200 bg-white text-slate-600 transition hover:bg-slate-50 hover:text-slate-900 dark:border-slate-800 dark:bg-slate-900 dark:text-slate-300 dark:hover:bg-slate-800 dark:hover:text-white"
        >
          <Settings className="h-4 w-4" />
          {hasAttentionBadge && (
            <span
              className="absolute top-1 right-1 h-2 w-2 rounded-full bg-amber-500 ring-2 ring-white dark:ring-slate-900"
              aria-hidden="true"
            />
          )}
        </button>
      </div>
    </header>
  );
}
