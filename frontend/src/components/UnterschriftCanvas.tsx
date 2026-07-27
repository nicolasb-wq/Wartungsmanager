// AP 7.3: Canvas-Unterschrift. Die drei Plan-Stolperfallen sind adressiert:
//  * Pointer-Events (deckt Touch + Maus + Stift ab)
//  * touch-action:none — sonst scrollt die Seite beim Zeichnen
//  * devicePixelRatio-Skalierung — sonst unscharf auf Retina/Smartphone
import { useEffect, useRef, useState } from 'react'

export default function UnterschriftCanvas(props: {
  onChange: (dataUrl: string | null) => void
}) {
  const canvasRef = useRef<HTMLCanvasElement>(null)
  const drawing = useRef(false)
  const last = useRef<{ x: number; y: number } | null>(null)
  const [leer, setLeer] = useState(true)
  // Aktuellen „leer"-Wert für den ResizeObserver lesbar halten (ohne Neu-Abo).
  const leerRef = useRef(true)
  leerRef.current = leer

  useEffect(() => {
    const canvas = canvasRef.current!
    const setup = () => {
      const dpr = window.devicePixelRatio || 1
      const rect = canvas.getBoundingClientRect()
      // width/height NEU zu setzen leert die Zeichenfläche — deshalb die
      // Backing-Store-Skalierung IMMER frisch einstellen (identity + scale).
      canvas.width = rect.width * dpr
      canvas.height = rect.height * dpr
      const ctx = canvas.getContext('2d')!
      ctx.setTransform(1, 0, 0, 1, 0, 0)
      ctx.scale(dpr, dpr)
      ctx.lineWidth = 2.2
      ctx.lineCap = 'round'
      ctx.lineJoin = 'round'
      ctx.strokeStyle = '#1c2126'
    }
    setup()

    // Bei Größenänderung/Rotation neu vermessen — sonst passen CSS-Pixel-Koordinaten
    // nicht mehr zur skalierten Fläche und die Unterschrift zeichnet versetzt.
    // Nur neu aufsetzen, solange NOCH LEER — ein Reset würde sonst eine bereits
    // erfasste Unterschrift löschen (seltener Rotations-Fall, Datenverlust wäre schlimmer).
    const ro = new ResizeObserver(() => { if (leerRef.current) setup() })
    ro.observe(canvas)
    return () => ro.disconnect()
  }, [])

  const pos = (e: React.PointerEvent) => {
    const rect = canvasRef.current!.getBoundingClientRect()
    return { x: e.clientX - rect.left, y: e.clientY - rect.top }
  }

  const down = (e: React.PointerEvent) => {
    canvasRef.current!.setPointerCapture(e.pointerId)
    drawing.current = true
    last.current = pos(e)
  }
  const move = (e: React.PointerEvent) => {
    if (!drawing.current || !last.current) return
    const p = pos(e)
    const ctx = canvasRef.current!.getContext('2d')!
    ctx.beginPath()
    ctx.moveTo(last.current.x, last.current.y)
    // Quadratische Glättung: Mittelpunkt als Kurvenziel (AP 7.3 Schritt 1)
    ctx.quadraticCurveTo(last.current.x, last.current.y,
      (last.current.x + p.x) / 2, (last.current.y + p.y) / 2)
    ctx.lineTo(p.x, p.y)
    ctx.stroke()
    last.current = p
    if (leer) { setLeer(false); props.onChange(canvasRef.current!.toDataURL('image/png')) }
  }
  const up = () => {
    drawing.current = false
    last.current = null
    if (!leer) props.onChange(canvasRef.current!.toDataURL('image/png'))
  }

  const clear = () => {
    const canvas = canvasRef.current!
    canvas.getContext('2d')!.clearRect(0, 0, canvas.width, canvas.height)
    setLeer(true)
    props.onChange(null)
  }

  return (
    <div>
      <canvas
        ref={canvasRef}
        role="img"
        aria-label={leer
          ? 'Unterschriftfeld — mit Maus, Finger oder Stift zeichnen'
          : 'Unterschriftfeld — Unterschrift erfasst'}
        onPointerDown={down} onPointerMove={move} onPointerUp={up} onPointerCancel={up}
        style={{ touchAction: 'none' }}
        className="h-36 w-full rounded border border-(--color-line) bg-white"
      />
      <div className="mt-1 flex items-center justify-between text-xs text-(--color-ink-muted)">
        <span>{leer ? 'Hier unterschreiben' : 'Unterschrift erfasst'}</span>
        <button onClick={clear} className="text-(--color-accent) hover:underline">Löschen</button>
      </div>
    </div>
  )
}
