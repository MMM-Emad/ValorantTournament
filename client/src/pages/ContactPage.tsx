import { useEffect } from 'react'
import { useLocation } from 'react-router-dom'
import { Panel, SectionTitle } from '../components/ui'

export const CONTACT_EMAIL = 'mahmoudkhalifa.dev@gmail.com'
export const CONTACT_WHATSAPP = '01096430056'

const HOST_SUBJECT = 'Hosting a tournament - Valorant 5v5'

export default function ContactPage() {
  const location = useLocation()

  useEffect(() => {
    if (location.hash === '#host') {
      document.getElementById('host')?.scrollIntoView()
    }
  }, [location.hash])

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Get in touch" title="Contact" />

      <p className="mt-6 max-w-xl text-[14px] leading-relaxed text-val-muted">
        Run your own tournament on the site. Get in touch and we will set it up with you.
      </p>

      <section id="host" className="mt-10 scroll-mt-24">
        <Panel className="p-6 sm:p-8">
          <div className="flex items-center gap-3">
            <span className="h-px w-8 bg-val-red" />
            <p className="label">Organisers</p>
          </div>
          <h3 className="mt-4 text-[22px]">Host a tournament</h3>
                    <p className="mt-3 max-w-xl text-[14px] leading-relaxed text-val-muted">
            Run your Valorant 5v5 tournament here, with registration, teams, brackets, map veto and results all on one site.
          </p>

          <div className="mt-8 border-t border-line-soft pt-6">
            <p className="text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted">Email</p>
            <a
              href={'mailto:' + CONTACT_EMAIL + '?subject=' + encodeURIComponent(HOST_SUBJECT)}
              className="cut-btn mt-3 inline-flex h-[46px] items-center bg-val-red px-6 text-[15px] font-bold normal-case tracking-[0.01em] text-white transition-colors duration-200 hover:bg-val-red-dark"
            >
              {CONTACT_EMAIL}
            </a>
          </div>

          <div className="mt-8 border-t border-line-soft pt-6">
            <p className="text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted">WhatsApp</p>
            <a
              href={'https://wa.me/2' + CONTACT_WHATSAPP}
              target="_blank"
              rel="noreferrer"
              className="cut-btn mt-3 inline-flex h-[46px] items-center bg-val-red px-6 text-[15px] font-bold normal-case tracking-[0.01em] text-white transition-colors duration-200 hover:bg-val-red-dark"
            >
              {CONTACT_WHATSAPP}
            </a>
          </div>
        </Panel>
      </section>
    </div>
  )
}
