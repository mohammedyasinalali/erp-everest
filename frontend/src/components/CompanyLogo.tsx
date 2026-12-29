import { useCompanyFavicon, useCompanyLogo } from '../lib/companyLogo'

/**
 * The company's uploaded logo, or the written name when none was uploaded. With `alone`, an uploaded logo stands on
 * its own (the sign-in page shows it large); otherwise the name stays beside it (the menu shows it small). It also
 * puts the logo on the browser tab, which keeps it on pages that don't show it.
 */
export default function CompanyLogo({
  className,
  imageClassName,
  alone = false,
}: {
  className?: string
  imageClassName?: string
  alone?: boolean
}) {
  const url = useCompanyLogo()
  useCompanyFavicon()
  if (url && alone) return <img className={imageClassName} src={url} alt="Everest Education" />
  return (
    <div className={className}>
      {url && <img className={imageClassName} src={url} alt="" />}
      EVEREST <span>EDU</span>
    </div>
  )
}
