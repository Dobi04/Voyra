import { formatDate } from '../../lib/format';
import { getFormClasses } from '../../lib/themeClasses';
import type { OrganisationDetails } from '../../types/organisation';

type Props = { isDark: boolean; organisation: OrganisationDetails };

function describePlan({ subscriptionType, monthlyPrice, yearlyPrice }: OrganisationDetails) {
  if (subscriptionType === 'Free') return 'Free';
  const prices = [monthlyPrice && `${monthlyPrice.toFixed(2)} per month`, yearlyPrice && `${yearlyPrice.toFixed(2)} per year`];
  return ['Paid', ...prices.filter(Boolean)].join(' · ');
}

export default function OrganisationAbout({ isDark, organisation }: Props) {
  const classes = getFormClasses(isDark);
  const details = [
    { label: 'Plan', value: describePlan(organisation) },
    { label: 'Owner', value: organisation.ownerUsername ?? 'The ownership is being transferred' },
    { label: 'Created', value: formatDate(organisation.createdAt) },
  ];

  return (
    <section className={classes.card} aria-labelledby="aboutTitle">
      <h2 id="aboutTitle" className={`text-lg font-bold ${classes.title}`}>About</h2>
      <p className={`mt-3 text-sm leading-6 whitespace-pre-line wrap-anywhere ${classes.text}`}>{organisation.organisationDescription || 'No description available.'}</p>
      <dl className="mt-4 flex flex-wrap gap-x-8 gap-y-3">
        {details.map((detail) => (
          <div key={detail.label} className="min-w-0">
            <dt className={`text-xs ${classes.muted}`}>{detail.label}</dt>
            <dd className={`mt-1 text-sm font-semibold wrap-anywhere ${classes.title}`}>{detail.value}</dd>
          </div>
        ))}
      </dl>
    </section>
  );
}
