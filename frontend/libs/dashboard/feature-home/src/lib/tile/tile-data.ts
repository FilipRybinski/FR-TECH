import { computed, inject, type Signal } from '@angular/core';
import {
  AdminApi,
  ADMIN_PATHS,
  recentSentQueryOptions,
  userCountsQueryOptions,
} from '@fr-tech/admin/data-access';
import {
  PhotoDropApi,
  summaryQueryOptions,
} from '@fr-tech/photo-drop/data-access';
import { APP_PATHS } from '@fr-tech/shared/util-models';
import { injectQuery } from '@tanstack/angular-query';

import type { HomeKey } from '../home-keys';

export type TileTone = 'success' | 'warning' | 'muted';

/** One line of a tile list ("Wesele Ani i Tomka · 214 zdjęć · do 14.12 · Zbiera"). */
interface TileRow {
  id: string;
  title: string;
  sub: HomeKey;
  params: Record<string, string | number>;
  pill: HomeKey;
  tone: TileTone;
  link: readonly string[];
}

/** Live content of a module tile. */
export interface TileData {
  loading: boolean;
  error: boolean;
  stats: { value: string; label: HomeKey }[];
  line: HomeKey;
  lineParams: Record<string, string | number>;
  rows: TileRow[];
  /** Shown instead of rows when there are none ("Nowe wydarzenie →"). */
  emptyLink: { label: HomeKey; link: readonly string[] } | null;
  retry: () => void;
}

/**
 * "Zbiórka zdjęć": `GET /PhotoDrop/summary` (active drops, photos, today),
 * loaded only while the tile is on the dashboard.
 */
export function injectPhotoDropTile(
  enabled: Signal<boolean>,
  lang: Signal<string>,
): Signal<TileData> {
  const api = inject(PhotoDropApi);
  const summary = injectQuery(() => ({
    ...summaryQueryOptions(api),
    enabled: enabled(),
  }));
  return computed(() => {
    const data = summary.data();
    const locale = lang() === 'en' ? 'en-GB' : 'pl-PL';
    const day = new Intl.DateTimeFormat(locale, {
      day: '2-digit',
      month: '2-digit',
    });
    const active = (data?.events ?? []).filter((e) => e.status === 'active');
    return {
      loading: summary.isPending(),
      error: summary.isError(),
      stats: [
        { value: String(data?.activeEvents ?? 0), label: 'home.photo.active' },
        { value: String(data?.photosTotal ?? 0), label: 'home.photo.photos' },
        { value: `+${data?.photosToday ?? 0}`, label: 'home.photo.today' },
      ],
      line:
        data && data.activeEvents > 0 ? 'home.photo.line' : 'home.photo.none',
      lineParams: {
        active: data?.activeEvents ?? 0,
        photos: data?.photosTotal ?? 0,
      },
      rows: active.map((e) => ({
        id: e.id,
        title: e.name,
        sub: e.closesAt ? 'home.photo.rowUntil' : 'home.photo.rowPhotos',
        params: {
          count: e.photos,
          date: e.closesAt ? day.format(new Date(e.closesAt)) : '',
        },
        pill: 'home.photo.collecting',
        tone: 'success',
        link: [APP_PATHS.photoDrop, e.id],
      })),
      emptyLink: { label: 'home.photo.new', link: [APP_PATHS.photoDropNew] },
      retry: () => void summary.refetch(),
    };
  });
}

/** "Administracja": accounts, accounts waiting for confirmation, recent sends. */
export function injectAdminTile(enabled: Signal<boolean>): Signal<TileData> {
  const api = inject(AdminApi);
  const counts = injectQuery(() => ({
    ...userCountsQueryOptions(api),
    enabled: enabled(),
  }));
  const recent = injectQuery(() => ({
    ...recentSentQueryOptions(api),
    enabled: enabled(),
  }));
  return computed(() => {
    const c = counts.data();
    const sent = recent.data() ?? [];
    const announcements = sent.filter(
      (s) => s.kind === 'announcement' && s.status === 'active',
    ).length;
    const pending = c?.pending ?? 0;
    return {
      loading: counts.isPending(),
      error: counts.isError(),
      stats: [
        { value: String(c?.all ?? 0), label: 'home.admin.accounts' },
        { value: String(pending), label: 'home.admin.pending' },
        { value: String(announcements), label: 'home.admin.announcements' },
      ],
      line: pending > 0 ? 'home.admin.line' : 'home.admin.lineNone',
      lineParams: { count: pending },
      rows: sent.map((s) => ({
        id: s.id,
        title: s.title,
        sub: 'home.admin.sent',
        params: {},
        pill: s.status === 'active' ? 'home.admin.active' : 'home.admin.sent',
        tone: s.status === 'active' ? 'warning' : 'muted',
        link: [ADMIN_PATHS.sent],
      })),
      emptyLink: null,
      retry: () => {
        void counts.refetch();
        void recent.refetch();
      },
    };
  });
}
