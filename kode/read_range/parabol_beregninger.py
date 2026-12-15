"""
Beregninger til tabel~\\ref{tab:parabol}: parabolantenner ved 865,7 MHz.

Formler:
  (1) Forstærkning:  G = 10*log10( k * (pi*D/lambda)^2 )   [dBi]
      ARRL Antenna Book, 18. udg., s. 18-16, Eq. 1
  (2) Åbningsvinkel: psi ≈ 70*lambda/D                       [grader]
      ARRL Antenna Book, 18. udg., s. 18-17, Eq. 2
  (3) Lyskeglens bredde i afstanden d: b = 2*d*tan(psi/2)     [m]
      (geometri)
  (4) Effekt ind i antennen: P_ind = EIRP - G                 [dBm]
      (definition af EIRP, kabeltab ses bort fra)

Kør:  python3 parabol_beregninger.py
Kræver kun Pythons standardbibliotek.
"""

import math

# --- Parametre ---------------------------------------------------------------
C = 299_792_458          # lysets hastighed [m/s]
F = 865.7e6              # frekvens [Hz] (ETSI-kanal 865,7 MHz, som i resten af rapporten)
K = 0.55                 # effektivitetsfaktor (ARRL: "usually about 55%")
EIRP_DBM = 48.7          # nødvendig EIRP for at detektere tagget på 100 m [dBm]
AFSTAND = 100            # afstand for lyskeglens bredde [m]
DIAMETRE = [0.5, 1.0, 1.2, 1.5, 2.0, 3.0]  # parabolens diameter [m]

# --- Formler -----------------------------------------------------------------
def boelgelaengde(f):
    """Bølgelængde [m] ved frekvensen f [Hz]."""
    return C / f

def forstaerkning_dbi(D, f, k=K):
    """Lign. (1): forstærkning i dBi. D og lambda i samme enhed."""
    lam = boelgelaengde(f)
    return 10 * math.log10(k * (math.pi * D / lam) ** 2)

def aabningsvinkel_grader(D, f):
    """Lign. (2): åbningsvinkel mellem -3 dB-punkterne i grader."""
    return 70 * boelgelaengde(f) / D

def lyskegle_bredde(psi_grader, d):
    """Lign. (3): bredden af lyskeglen (-3 dB) i afstanden d."""
    return 2 * d * math.tan(math.radians(psi_grader / 2))

def dbm_til_watt(p_dbm):
    return 10 ** (p_dbm / 10) / 1000

# --- Kontrol mod ARRL Table 3 (902 MHz, diameter i fod) ----------------------
def kontrol_arrl():
    arrl_902 = {2: 12.5, 4: 18.5, 6: 22.0, 10: 26.5, 15: 30.0, 20: 32.5, 30: 36.0}
    print("Kontrol mod ARRL Table 3, 902 MHz (bogen runder ned til nærmeste 0,5 dB)")
    print(f"{'D [ft]':>7} {'D [m]':>7} {'ARRL [dBi]':>11} {'Beregnet [dBi]':>15} {'Afvigelse':>10}")
    for fod, arrl in arrl_902.items():
        D_m = fod * 0.3048
        g = forstaerkning_dbi(D_m, 902e6)
        print(f"{fod:>7} {D_m:>7.3f} {arrl:>11.1f} {g:>15.2f} {g - arrl:>+10.2f}")
    print()

# --- Hovedtabel --------------------------------------------------------------
def beregn_tabel():
    raekker = []
    for D in DIAMETRE:
        g = forstaerkning_dbi(D, F)
        psi = aabningsvinkel_grader(D, F)
        p_ind_dbm = EIRP_DBM - g
        raekker.append({
            "D": D,
            "G": g,
            "psi": psi,
            "P_dBm": p_ind_dbm,
            "P_W": dbm_til_watt(p_ind_dbm),
            "b": lyskegle_bredde(psi, AFSTAND),
        })
    return raekker


def udskriv_tabel(raekker):
    print(f"Parabolantenner ved {F/1e6:.1f} MHz (lambda = {boelgelaengde(F):.4f} m), "
          f"k = {K}, EIRP = {EIRP_DBM} dBm, afstand = {AFSTAND} m")
    print(f"{'D [m]':>6} {'G [dBi]':>8} {'psi [°]':>8} {'P_ind [dBm]':>12} "
          f"{'P_ind [W]':>10} {'b [m]':>7}")
    for r in raekker:
        print(f"{r['D']:>6.1f} {r['G']:>8.2f} {r['psi']:>8.2f} {r['P_dBm']:>12.2f} "
              f"{r['P_W']:>10.3f} {r['b']:>7.2f}")
    print()


def komma(x, decimaler):
    """Dansk decimaltegn."""
    return f"{x:.{decimaler}f}".replace(".", ",")


def udskriv_latex(raekker):
    print("LaTeX-rækker til tabel~\\ref{tab:parabol}:")
    for r in raekker:
        print(f"{komma(r['D'], 1)}\\,m & {komma(r['G'], 1)}\\,dBi & "
              f"{r['psi']:.0f}\\textdegree & {komma(r['P_W'], 1)}\\,W & "
              f"{r['b']:.0f}\\,m \\\\")


if __name__ == "__main__":
    kontrol_arrl()
    tabel = beregn_tabel()
    udskriv_tabel(tabel)
    udskriv_latex(tabel)
