import { Link } from 'react-router-dom'

export default function HomePage() {
  return (
    <section className="relative">
      <p className="font-display uppercase tracking-[0.3em] text-val-red text-sm">Tournaments</p>
      <h1 className="mt-3 text-5xl md:text-7xl leading-none">
        Compete.
        <br />
        <span className="text-val-red">Climb.</span>
      </h1>
      <p className="mt-6 max-w-xl text-val-muted">
        Register a squad, play the bracket, and see every result go up live.
      </p>

      <div className="mt-10 flex flex-wrap gap-3">
        <Link
          to="/admin/maps"
          className="chamfer bg-val-red px-6 py-3 font-display uppercase tracking-widest text-ink-deep hover:bg-val-red/90 transition-colors"
        >
          Manage maps
        </Link>
        <Link
          to="/login"
          className="chamfer border border-line px-6 py-3 font-display uppercase tracking-widest hover:border-val-red hover:text-val-red transition-colors"
        >
          Admin sign in
        </Link>
      </div>
    </section>
  )
}
