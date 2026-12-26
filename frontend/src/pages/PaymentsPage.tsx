import { useOutletContext } from 'react-router-dom';
import paymentDark from '../assets/icons/payement-dark.png';
import paymentLight from '../assets/icons/payement-light.png';
import type { LayoutOutletContext } from '../layouts/MainLayout';

const plannedFeatures = [
  { title: 'Membership payments', description: 'Pay monthly or yearly for the organisations you join.' },
  { title: 'Payment history', description: 'See every payment and its status in one place.' },
  { title: 'Payment methods', description: 'Choose how you want to pay.' },
];

/** Payments are not implemented yet. */
export default function PaymentsPage() {
  const outletContext = useOutletContext<LayoutOutletContext | undefined>();
  const isDark = outletContext?.theme === 'dark';

  const cardClasses = isDark ? 'border-slate-800 bg-slate-900' : 'border-slate-200 bg-white';
  const titleClasses = isDark ? 'text-white' : 'text-slate-900';
  const textClasses = isDark ? 'text-slate-300' : 'text-slate-600';
  const accentClasses = isDark ? 'border-brand-500/30 bg-brand-500/10 text-brand-300' : 'border-brand-200 bg-brand-50 text-brand-700';

  return (
    <section className="space-y-4" aria-label="Payments page">
      <div className={`rounded-2xl border p-5 shadow-sm ${cardClasses}`}>
        <h1 className={`text-2xl font-black ${titleClasses}`}>Payments</h1>
        <p className={`mt-3 text-sm ${textClasses}`}>Memberships and payments for your organisations.</p>
      </div>

      <div className={`flex flex-col items-center rounded-2xl border px-5 py-12 text-center shadow-sm ${cardClasses}`}>
        <img src={isDark ? paymentDark : paymentLight} alt="" className="h-20 w-20 rounded-3xl object-cover" />
        <p className={`mt-5 rounded-full border px-3 py-1 text-xs font-semibold ${accentClasses}`}>Coming soon</p>
        <h2 className={`mt-4 text-xl font-black ${titleClasses}`}>We are still working on payments</h2>
        <p className={`mt-2 max-w-md text-sm leading-6 ${textClasses}`}>
          You cannot pay through Voyra yet. Here is what this page will offer.
        </p>
      </div>

      <ul className="grid gap-4 md:grid-cols-3">
        {plannedFeatures.map((feature) => (
          <li key={feature.title} className={`rounded-2xl border p-5 shadow-sm ${cardClasses}`}>
            <h3 className={`text-sm font-bold ${titleClasses}`}>{feature.title}</h3>
            <p className={`mt-2 text-sm leading-6 ${textClasses}`}>{feature.description}</p>
          </li>
        ))}
      </ul>
    </section>
  );
}
