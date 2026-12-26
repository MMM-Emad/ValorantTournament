import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { feedbackQuery } from '../../api/feedback'
import { formatDate } from '../../components/TournamentCard'
import { Button, EmptyState, Panel, PanelSkeleton, SkeletonRegion } from '../../components/ui'
import { errorMessage } from '../../lib/api'

const PAGE_SIZE = 20

export default function FeedbackPage() {
  const [page, setPage] = useState(1)
  const { data, isLoading, isError, error } = useQuery(feedbackQuery(page, PAGE_SIZE))

  const items = data?.items ?? []
  const totalPages = data?.totalPages ?? 1

  return (
    <div className="mx-auto max-w-5xl px-5 py-12">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">Admin</p>
      </div>

      <div className="mt-5 flex flex-wrap items-end justify-between gap-6">
        <h1 className="text-5xl">Feedback</h1>

        {data && (
          <div className="cut-tl-br border border-line bg-surface/50 px-5 py-3">
            <p className="text-[12px] uppercase tracking-[0.2em] text-val-muted">Messages</p>
            <p className="mt-1 font-display text-2xl tabular">{data.totalCount}</p>
          </div>
        )}
      </div>

      {isLoading && (
        <SkeletonRegion label="Loading feedback" className="mt-8 space-y-4">
          <PanelSkeleton lines={3} className="p-5" />
          <PanelSkeleton lines={3} className="p-5" />
          <PanelSkeleton lines={3} className="p-5" />
        </SkeletonRegion>
      )}

      {isError && (
        <p className="mt-8 border-l-2 border-val-red bg-val-red/10 px-3 py-2 text-sm text-val-red">
          {errorMessage(error)}
        </p>
      )}

      {data && items.length === 0 && (
        <div className="mt-8">
          <EmptyState
            title="No feedback yet"
            hint="Everything sent from the feedback page lands here, newest first."
          />
        </div>
      )}

      <div className="mt-8 space-y-4">
        {items.map((item) => (
          <Panel key={item.id} className="p-5">
            <div className="flex flex-wrap items-baseline justify-between gap-3 border-b border-line-soft pb-3">
              <p className="font-display text-[18px] font-bold uppercase tracking-[0.02em] text-val-white">
                {item.name ?? 'Anonymous'}
              </p>
              <p className="text-[12px] font-bold uppercase tracking-[0.14em] text-val-muted">
                {formatDate(item.createdAt)}
              </p>
            </div>

            {item.email ? (
              <a
                href={
                  'mailto:' +
                  item.email +
                  '?subject=' +
                  encodeURIComponent('Re: your Clutched feedback') +
                  '&body=' +
                  encodeURIComponent('\n\n---\nYour message:\n' + item.message)
                }
                className="mt-3 inline-block text-[13px] text-val-red hover:underline"
              >
                {item.email}
              </a>
            ) : (
              <p className="mt-3 text-[13px] text-val-muted">No email left</p>
            )}

            <p className="mt-3 whitespace-pre-line text-[14px] leading-relaxed text-val-white/80">
              {item.message}
            </p>
          </Panel>
        ))}
      </div>

      {totalPages > 1 && (
        <div className="mt-8 flex items-center justify-between gap-4">
          <Button
            variant="ghost"
            size="sm"
            disabled={page <= 1}
            onClick={() => setPage((current) => Math.max(1, current - 1))}
          >
            Newer
          </Button>
          <p className="text-[12px] font-bold uppercase tracking-[0.14em] text-val-muted">
            Page {page} of {totalPages}
          </p>
          <Button
            variant="ghost"
            size="sm"
            disabled={page >= totalPages}
            onClick={() => setPage((current) => current + 1)}
          >
            Older
          </Button>
        </div>
      )}
    </div>
  )
}
