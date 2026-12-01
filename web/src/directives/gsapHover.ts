import gsap from 'gsap'
import type { Directive } from 'vue'

const gsapHover: Directive<HTMLElement> = {
  mounted(el) {
    el.style.overflow = 'hidden'
    el.style.position = 'relative'

    const shimmer = document.createElement('span')
    shimmer.style.cssText = `
      position: absolute; inset: 0; z-index: 1; pointer-events: none;
      background: radial-gradient(600px circle at var(--mx, -999px) var(--my, -999px),
        rgba(168, 85, 247, 0.07) 0%, transparent 70%);
      opacity: 0; transition: opacity 0.3s;
    `
    el.appendChild(shimmer)

    const onEnter = () => {
      gsap.to(el, { scale: 1.015, y: -2, duration: 0.25, ease: 'power2.out' })
      shimmer.style.opacity = '1'
    }
    const onLeave = () => {
      gsap.to(el, { scale: 1, y: 0, duration: 0.3, ease: 'power2.inOut' })
      shimmer.style.opacity = '0'
    }
    const onMove = (e: MouseEvent) => {
      const rect = el.getBoundingClientRect()
      el.style.setProperty('--mx', `${e.clientX - rect.left}px`)
      el.style.setProperty('--my', `${e.clientY - rect.top}px`)
    }

    el.addEventListener('mouseenter', onEnter)
    el.addEventListener('mouseleave', onLeave)
    el.addEventListener('mousemove', onMove)
    ;(el as any).__gsapHover = { onEnter, onLeave, onMove, shimmer }
  },
  unmounted(el) {
    const h = (el as any).__gsapHover
    if (h) {
      el.removeEventListener('mouseenter', h.onEnter)
      el.removeEventListener('mouseleave', h.onLeave)
      el.removeEventListener('mousemove', h.onMove)
      if (h.shimmer?.parentNode) h.shimmer.parentNode.removeChild(h.shimmer)
      delete (el as any).__gsapHover
    }
  },
}

export default gsapHover
export { gsapHover }
