import AdminFeedbackList from './admin/FeedbackPage'
import FeedbackForm from '../components/FeedbackForm'
import { Panel, SectionTitle } from '../components/ui'
import { useSession } from '../lib/session'
import { CONTACT_EMAIL } from './ContactPage'

// One page for both audiences: players get the form, admins get the list.
export default function FeedbackPage() {
  const user = useSession()
  if (user?.role === 'Admin') {
    return <AdminFeedbackList />
  }

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Get in touch" title="Feedback" />

      <p className="mt-6 max-w-xl text-[14px] leading-relaxed text-val-muted">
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
