type Props = {
  name: string;
  logo: string | null;
  sizeClasses: string;
};

/** The logo, or the initials of an organisation without one. */
export default function OrganisationLogo({ name, logo, sizeClasses }: Props) {
  if (logo) return <img src={logo} alt="" className={`shrink-0 rounded-2xl object-cover ${sizeClasses}`} />;

  const initials = name.trim().split(/\s+/).slice(0, 2).map((word) => word[0]).join('').toUpperCase();
  return (
    <div className={`flex shrink-0 items-center justify-center rounded-2xl bg-linear-to-br from-[#D95F0E] via-[#F28C1E] to-[#F2B03D] text-sm font-black text-white ${sizeClasses}`}>
      {initials || '?'}
    </div>
  );
}
