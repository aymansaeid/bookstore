import { useTranslation } from 'react-i18next';

import { paths } from '@/app/paths';
import { useEfendiAvailable } from '@/features/assistant/queries';
import { AccountHeader } from '@/features/account/components/AccountHeader';
import shared from '@/features/account/components/account.module.css';
import { ButtonLink } from '@/shared/ui/Button/Button';
import { EffendiAvatar } from '@/shared/ui/EffendiAvatar/EffendiAvatar';

/**
 * «محادثاتي مع أفندي» (spec 5.9). The API keeps the current conversation
 * (it follows the account after sign-in), but has no list of past ones yet,
 * so this points to the current chat instead of showing sample chats.
 */
export default function AccountChatsPage() {
  const { t } = useTranslation('account', { keyPrefix: 'chats' });
  const efendi = useEfendiAvailable();
  return (
    <>
      <AccountHeader title={t('title')} />
      <div className={shared.empty}>
        <EffendiAvatar size={64} />
        <p>{t('text')}</p>
        <p className={shared.muted}>{t('soon')}</p>
        {efendi && (
          <ButtonLink to={paths.askEfendi} variant="ink" size="sm">
            {t('meet')}
          </ButtonLink>
        )}
      </div>
    </>
  );
}
