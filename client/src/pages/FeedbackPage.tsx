import { Suspense, lazy } from 'react'
import FeedbackForm from '../components/FeedbackForm'
import { Panel, PanelSkeleton, SectionTitle, SkeletonRegion } from '../components/ui'
import { useSession } from '../lib/session'
import { CONTACT_EMAIL } from './ContactPage'

// The admin list is code-split like the other admin pages: players
// opening the form never download it.
const AdminFeedbackList = lazy(() => import('./admin/FeedbackPage'))

// One page for both audiences: players get the form, admins get the list.
export default function FeedbackPage() {
  const user = useSession()
  if (user?.role === 'Admin') {
    return (
      <Suspense
        fallback={
          <div className="mx-auto max-w-6xl px-5 py-14">
            <SkeletonRegion label="Loading page">
              <PanelSkeleton lines={5} />
            </SkeletonRegion>
          </div>
        }
      >
        <AdminFeedbackList />
      </Suspense>
    )
  }

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Get in touch" title="Feedback" />

      <p className="mt-6 max-w-xl text-sm leading-relaxed text-val-muted">
        Played a tournament, or just had a look around? Tell us what worked and what did not. Name
        and email are optional.
      </p>

      <section className="mt-10">
        <Panel className="p-6 sm:p-8">
          <FeedbackForm />

          <p className="mt-6 border-t border-line-soft pt-5 text-[13px] leading-relaxed text-val-muted">
            Prefer email? Write to{' '}
            <a href={'mailto:' + CONTACT_EMAIL} className="break-all text-val-red hover:underline">
              {CONTACT_EMAIL}
            </a>
          </p>
        </Panel>
      </section>
    </div>
  )
}
