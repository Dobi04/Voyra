import { useState } from 'react';
import { uploadOrganisationLogo } from '../../api/organisations';
import LogoDropzone from '../../components/LogoDropzone';
import { getErrorMessage } from '../../lib/http';
import type { OrganisationDetails, OrganisationPayload } from '../../types/organisation';

type Props = {
  isDark: boolean;
  /** The organisation to edit. Without it, the form starts empty. */
  organisation?: OrganisationDetails;
  /** Without it, the visibility, plan and prices are not shown and stay as they are. */
  canEditTerms?: boolean;
  submitLabel: string;
  busyLabel: string;
  errorMessage: string;
  onSubmit: (data: OrganisationPayload) => Promise<void>;
  onCancel: () => void;
  onBusyChange: (isBusy: boolean) => void;
};

type FormState = {
  organisationName: string;
  organisationDescription: string;
  visibility: 'Public' | 'Private';
  type: string;
  subscriptionType: 'Free' | 'Paid';
  monthlyPrice: string;
  yearlyPrice: string;
};

/** The API stores this for organisations without a type. */
const noType = 'NoneAdded';
const inputClasses = 'w-full rounded-xl border px-4 py-3 text-sm outline-none transition focus:border-brand-500 focus:ring-2 focus:ring-brand-500/30 ';

export default function OrganisationForm({ isDark, organisation, canEditTerms = true, submitLabel, busyLabel, errorMessage, onSubmit, onCancel, onBusyChange }: Props) {
  const [form, setForm] = useState<FormState>({
    organisationName: organisation?.organisationName ?? '',
    organisationDescription: organisation?.organisationDescription ?? '',
    visibility: organisation?.visibility ?? 'Private',
    type: organisation && organisation.type !== noType ? organisation.type : '',
    subscriptionType: organisation?.subscriptionType ?? 'Free',
    monthlyPrice: organisation?.monthlyPrice?.toString() ?? '',
    yearlyPrice: organisation?.yearlyPrice?.toString() ?? '',
  });
  const [error, setError] = useState<string | null>(null);
  const [isBusy, setIsBusy] = useState(false);
  const [logoFile, setLogoFile] = useState<File | null>(null);
  // Empty while a new file waits for its upload. Kept after it, so a retry does not upload the same file again.
  const [logoUrl, setLogoUrl] = useState(organisation?.organisationLogo ?? '');
  const fieldsClass = `${inputClasses}${isDark ? 'border-slate-700 bg-slate-800 text-white' : 'border-slate-200 bg-white text-slate-900'}`;
  const labelClass = `mb-2 block text-xs uppercase tracking-[0.15em] ${isDark ? 'text-slate-400' : 'text-slate-600'}`;

  const updateField = (field: keyof FormState, value: string) => setForm({ ...form, [field]: value });

  const handleLogoChange = (file: File | null) => {
    setLogoFile(file);
    setLogoUrl('');
  };

  const changeBusy = (value: boolean) => {
    setIsBusy(value);
    onBusyChange(value);
  };

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setError(null);

    if (!form.organisationName.trim() || !form.organisationDescription.trim()) {
      setError('Please complete all required fields.');
      return;
    }

    const monthlyPrice = Number(form.monthlyPrice);
    const yearlyPrice = Number(form.yearlyPrice);
    if (form.subscriptionType === 'Paid' && !(monthlyPrice > 0 || yearlyPrice > 0)) {
      setError('Enter a monthly or yearly price greater than zero.');
      return;
    }

    changeBusy(true);
    try {
      let organisationLogo = logoUrl;
      if (logoFile && !logoUrl) {
        organisationLogo = await uploadOrganisationLogo(logoFile);
        setLogoUrl(organisationLogo);
      }
      await onSubmit({
        organisationName: form.organisationName.trim(),
        organisationLogo,
        organisationDescription: form.organisationDescription.trim(),
        visibility: form.visibility,
        type: form.type.trim() || noType,
        subscriptionType: form.subscriptionType,
        ...(form.subscriptionType === 'Paid' ? {
          monthlyPrice: form.monthlyPrice ? monthlyPrice : null,
          yearlyPrice: form.yearlyPrice ? yearlyPrice : null,
        } : {}),
        // The form does not show the location, but saving without it would delete it.
        latitude: organisation?.latitude ?? null,
        longitude: organisation?.longitude ?? null,
      });
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, errorMessage));
    } finally {
      changeBusy(false);
    }
  };

  return (
    <form onSubmit={handleSubmit} className="space-y-5">
      <div>
        <label className={labelClass} htmlFor="organisationName">Name</label>
        <input id="organisationName" required maxLength={100} value={form.organisationName} onChange={(event) => updateField('organisationName', event.target.value)} className={fieldsClass} />
      </div>
      <div>
        <p className={labelClass}>Logo</p>
        <LogoDropzone isDark={isDark} file={logoFile} currentUrl={logoUrl} onChange={handleLogoChange} />
      </div>
      <div>
        <label className={labelClass} htmlFor="organisationDescription">Description</label>
        <textarea id="organisationDescription" required maxLength={1000} rows={5} value={form.organisationDescription} onChange={(event) => updateField('organisationDescription', event.target.value)} className={fieldsClass} />
      </div>
      <div className="grid gap-4 sm:grid-cols-2">
        {canEditTerms && <div>
          <label className={labelClass} htmlFor="visibility">Visibility</label>
          <select id="visibility" value={form.visibility} onChange={(event) => updateField('visibility', event.target.value)} className={fieldsClass}>
            <option value="Public">Public</option>
            <option value="Private">Private</option>
          </select>
        </div>}
        <div>
          <label className={labelClass} htmlFor="type">Type</label>
          <input id="type" maxLength={50} value={form.type} onChange={(event) => updateField('type', event.target.value)} className={fieldsClass} />
        </div>
        {canEditTerms && <div>
          <label className={labelClass} htmlFor="subscriptionType">Plan</label>
          <select id="subscriptionType" value={form.subscriptionType} onChange={(event) => updateField('subscriptionType', event.target.value)} className={fieldsClass}>
            <option value="Free">Free</option>
            <option value="Paid">Paid</option>
          </select>
        </div>}
        {canEditTerms && form.subscriptionType === 'Paid' && <>
          <div>
            <label className={labelClass} htmlFor="monthlyPrice">Monthly price</label>
            <input id="monthlyPrice" type="number" min="0" step="0.01" value={form.monthlyPrice} onChange={(event) => updateField('monthlyPrice', event.target.value)} className={fieldsClass} />
          </div>
          <div>
            <label className={labelClass} htmlFor="yearlyPrice">Yearly price</label>
            <input id="yearlyPrice" type="number" min="0" step="0.01" value={form.yearlyPrice} onChange={(event) => updateField('yearlyPrice', event.target.value)} className={fieldsClass} />
          </div>
        </>}
      </div>
      {!canEditTerms && <p className={`text-sm leading-6 ${isDark ? 'text-slate-300' : 'text-slate-600'}`}>Only the owner can change the visibility, plan and prices.</p>}
      {error && <p role="alert" className="rounded-2xl border border-rose-200 bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}
      <div className="flex flex-col-reverse gap-3 sm:flex-row sm:justify-end">
        <button type="button" onClick={onCancel} disabled={isBusy} className={`rounded-xl border px-4 py-3 text-sm font-semibold transition hover:border-brand-400 hover:text-brand-500 disabled:cursor-not-allowed disabled:opacity-50 ${isDark ? 'border-slate-700 text-slate-200 hover:bg-slate-800' : 'border-slate-200 text-slate-700 hover:bg-slate-50'}`}>Cancel</button>
        <button type="submit" disabled={isBusy} className="rounded-xl voyra-gradient px-4 py-3 text-sm font-semibold text-white transition hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-50">{isBusy ? busyLabel : submitLabel}</button>
      </div>
    </form>
  );
}
