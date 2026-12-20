import PySimpleGUI as sg
from datetime import datetime, timezone
from epc_counter import load_epc_data, locate


def aktivitet(hours):
    """
    Returnerer aktivitetsniveauet baseret på 
    antallet af timer siden et tag blev læst.

    parameter:
    hours: Antallet af timer siden et tag sidst blev registreret.

    Returnerer:
    Funktionen returnerer en streng, der beskriver aktivitetsniveauet.
    """
    if hours <= 0.5:
        return "Meget Høj"
    elif hours <= 1.5:
        return "Høj"
    elif hours <= 2.5:
        return "Middel"
    elif hours <= 3.5:
        return "Lav"
    else:
        return "Meget lav"

def build_rows(epc_data):
    """
    Funktionen bygger rækkerne der bruges i GUI'en.
    Først oprettes en tom liste, der derefter fyldes med data.
    For-løkken gennemgår hver gang et ID_count går op, og henter dens epc_id og readers.
    Visse funktioner såsom locate og load_epc_data er importeret fra filen epc_counter.py.

    Parameter:
    epc_data: En ordbog, der indeholder EPC-data som hentes fra load_epc_data-funktionen.

    Returnerer:
    rows: Liste af de dataer der skal vises i GUI'en.
    """
    rows = []
    
    for ID_number, epc,room,first_seen,last_seen in locate(epc_data):

        time_last = datetime.fromisoformat(last_seen).replace(tzinfo=timezone.utc)
        time_first = datetime.fromisoformat(first_seen).replace(tzinfo=timezone.utc)

        hours = (datetime.now(timezone.utc) - time_last).total_seconds() / 3600
        rows.append([
            ID_number,
            epc,
            room,
            time_first.strftime("%H:%M:%S  %d-%m"),
            time_last.strftime("%H:%M:%S  %d-%m"),
            aktivitet(hours)
        ])


    return rows


def main():
    headings = ["ID", "EPC", "Rum", "Først set","Sidst set", "Aktiviteter"]
    layout = [
        [sg.Push(), sg.Text("", key="-CLOCK-")],
        [
            sg.Table(
                values=build_rows(load_epc_data()),
                headings=headings,
                key="-TABLE-",
                auto_size_columns=True,
                justification="left",
                num_rows=10,
            )
        ],
    ]

    window = sg.Window("Oversigt", layout)

    while True:
        event, values = window.read(timeout=1000)

        if event == sg.WIN_CLOSED:
            break

        window["-CLOCK-"].update(datetime.now(timezone.utc).strftime("Zulu tid: %H:%M:%S"))
        window["-TABLE-"].update(values=build_rows(load_epc_data()))

    window.close()
