import { useId, useState, type ReactNode } from 'react'

/** A section that starts closed and opens below its label. */
export const Fold = ({ label, children }: { label: string; children: ReactNode }) => {
  const [isOpen, setIsOpen] = useState(false)
  const contentId = useId()

  return (
    <div className="fold" data-open={isOpen}>
      <button
        type="button"
        className="fold-toggle"
        aria-expanded={isOpen}
        aria-controls={contentId}
        onClick={() => setIsOpen(!isOpen)}
      >
        <svg className="chevron" viewBox="0 0 12 12" aria-hidden="true">
          <path d="M4 2l4 4-4 4" />
        </svg>
        {label}
      </button>
      <div className="fold-body" id={contentId} inert={!isOpen}>
        <div className="fold-content">{children}</div>
      </div>
    </div>
  )
}
