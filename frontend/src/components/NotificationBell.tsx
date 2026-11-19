import { useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useMarkAllRead, useMarkRead, useNotifications, type NotificationItem } from '../notifications/api'
import { iconFor, messageText, timeAgo } from '../notifications/text'
import Icon from './Icon'
import styles from './NotificationBell.module.css'

/** The bell at the top of the sidebar: unread count, and the latest notifications in a panel. */
export default function NotificationBell() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const navigate = useNavigate()
  const notifications = useNotifications()
  const markRead = useMarkRead()
  const markAll = useMarkAllRead()
  const [open, setOpen] = useState(false)
  const box = useRef<HTMLDivElement>(null)

  // Close on a click outside or Esc.
  useEffect(() => {
    if (!open) return
    const onClick = (e: MouseEvent) => {
      if (box.current && !box.current.contains(e.target as Node)) setOpen(false)
    }
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false)
    document.addEventListener('mousedown', onClick)
    document.addEventListener('keydown', onKey)
    return () => {
      document.removeEventListener('mousedown', onClick)
      document.removeEventListener('keydown', onKey)
    }
  }, [open])

  const unread = notifications.data?.unread ?? 0
  const items = notifications.data?.items ?? []

  function openItem(item: NotificationItem) {
    if (!item.isRead) markRead.mutate(item.id)
    setOpen(false)
    if (item.link) void navigate(item.link)
  }

  return (
    <div className={styles.wrap} ref={box}>
      <button
        type="button"
        className={styles.bell}
        aria-label={unread > 0 ? t('notifications.bellUnread', { count: unread }) : t('notifications.bell')}
        aria-expanded={open}
        aria-haspopup="dialog"
        onClick={() => setOpen((o) => !o)}
      >
        <Icon name="bell" />
        {unread > 0 && <span className={styles.badge}>{unread > 9 ? '9+' : unread}</span>}
      </button>

      {open && (
        <div className={styles.panel} role="dialog" aria-label={t('notifications.title')}>
          <div className={styles.head}>
            <b>{t('notifications.title')}</b>
            {unread > 0 && (
              <button type="button" className="link-btn" onClick={() => markAll.mutate()}>
                {t('notifications.markAll')}
              </button>
            )}
          </div>
          {items.length === 0 ? (
            <p className={styles.empty}>{t('notifications.none')}</p>
          ) : (
            <ul className={styles.list}>
              {items.map((item) => {
                const { icon, tone } = iconFor(item.type)
                return (
                  <li key={item.id}>
                    <button
                      type="button"
                      className={`${styles.item} ${item.isRead ? '' : styles.unread}`}
                      onClick={() => openItem(item)}
                    >
                      <span className={`${styles.icon} ${styles[tone]}`}>
                        <Icon name={icon} size={18} />
                      </span>
                      <span className={styles.text}>
                        <span>{messageText(t, item.type, item.data, lang)}</span>
                        <small>{timeAgo(item.createdAt, lang)}</small>
                      </span>
                      {!item.isRead && <span className={styles.dot} aria-label={t('notifications.new')} />}
                    </button>
                  </li>
                )
              })}
            </ul>
          )}
        </div>
      )}
    </div>
  )
}
