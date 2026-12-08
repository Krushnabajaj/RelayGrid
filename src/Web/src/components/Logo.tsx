// The owner's logo artwork (docs/DESIGN_SYSTEM.md §9): the same image everywhere, only resized.
// Never recolour, redraw or crop it. Fixed-height files for chrome, width-based files for the hero.

export function NavLogo() {
  return (
    <img
      className="nav-logo"
      src="/brand/relaygrid-logo-h32.png"
      srcSet="/brand/relaygrid-logo-h32.png 1x, /brand/relaygrid-logo-h64.png 2x, /brand/relaygrid-logo-h96.png 3x"
      width={63}
      height={32}
      alt=""
    />
  );
}

export function HeroLogo() {
  return (
    <picture>
      <source
        type="image/webp"
        srcSet="/brand/relaygrid-logo-480w.webp 480w, /brand/relaygrid-logo-800w.webp 800w, /brand/relaygrid-logo-1200w.webp 1200w, /brand/relaygrid-logo-1600w.webp 1600w"
        sizes="(max-width: 640px) 90vw, 560px"
      />
      <img
        className="hero-logo"
        src="/brand/relaygrid-logo-800w.png"
        srcSet="/brand/relaygrid-logo-480w.png 480w, /brand/relaygrid-logo-800w.png 800w, /brand/relaygrid-logo-1200w.png 1200w, /brand/relaygrid-logo-1600w.png 1600w"
        sizes="(max-width: 640px) 90vw, 560px"
        width={800}
        height={404}
        alt="RelayGrid"
        fetchPriority="high"
      />
    </picture>
  );
}
