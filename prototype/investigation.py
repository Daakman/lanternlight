"""Cell Subtlety, Influence requisition, and Magister case boards.

Python is the reference implementation. C# Investigation.cs must match these
APIs and the fixtures in tests/investigation_parity_fixtures.json.
"""
from dataclasses import asdict, dataclass, field

from .data_loader import by_id, difficulty_penalty
from .dice import roll_test


def _norm(value: str) -> str:
    return "".join(ch for ch in str(value).lower() if ch.isalnum())


def _investigation_payload(data):
    if data and "investigation" in data:
        return data["investigation"]
    from .data_loader import load_all
    return load_all()["investigation"]


def ensure_investigation_state(character, data=None):
    """Fill the additive Influence field on new or legacy characters."""
    default = 25
    lo, hi = 0, 100
    if data and "investigation" in data:
        cfg = data["investigation"].get("influence") or {}
        default = int(cfg.get("default", 25))
        lo = int(cfg.get("min", 0))
        hi = int(cfg.get("max", 100))
    if not hasattr(character, "influence") or character.influence is None:
        character.influence = default
    character.influence = max(lo, min(hi, int(character.influence)))
    if not hasattr(character, "inventory") or character.inventory is None:
        character.inventory = []
    return character


def _owned_talent(character, talent_id, talent_name):
    names = {_norm(t) for t in getattr(character, "talents", [])}
    counts = getattr(character, "talent_counts", {}) or {}
    if counts.get(talent_id, 0) > 0:
        return True
    return _norm(talent_id) in names or _norm(talent_name) in names


def _clamp(value, lo, hi):
    return max(lo, min(hi, int(value)))


@dataclass
class Clue:
    id: str
    title: str
    category: str
    source: str = ""
    linked_lead_ids: list = field(default_factory=list)

    def to_dict(self):
        return {
            "id": self.id,
            "title": self.title,
            "category": self.category,
            "source": self.source,
            "linked_lead_ids": list(self.linked_lead_ids),
        }


@dataclass
class Lead:
    id: str
    title: str
    status: str = "uninvestigated"
    required_clue_count: int = 1
    prerequisite_clue_ids: list = field(default_factory=list)
    covert: bool = False
    skill_id: str = "awareness"
    clue_on_success: str | None = None
    insight_clue_id: str | None = None

    def to_dict(self):
        return {
            "id": self.id,
            "title": self.title,
            "status": self.status,
            "required_clue_count": self.required_clue_count,
            "prerequisite_clue_ids": list(self.prerequisite_clue_ids),
            "covert": bool(self.covert),
            "skill_id": self.skill_id,
            "clue_on_success": self.clue_on_success,
            "insight_clue_id": self.insight_clue_id,
        }


@dataclass
class CellState:
    """Acolyte cell cover plus the Magister's case board."""
    subtlety: int = 50
    clues: list = field(default_factory=list)
    leads: list = field(default_factory=list)
    heat_events: list = field(default_factory=list)
    heat: int = 0
    clock: int = 0
    case_id: str = ""
    conclusion_lead_id: str = ""
    required_lead_ids: list = field(default_factory=list)
    clue_catalog: list = field(default_factory=list)

    def to_dict(self):
        return {
            "subtlety": self.subtlety,
            "clues": [c.to_dict() if isinstance(c, Clue) else dict(c) for c in self.clues],
            "leads": [lead.to_dict() if isinstance(lead, Lead) else dict(lead) for lead in self.leads],
            "heat_events": [dict(event) for event in self.heat_events],
            "heat": self.heat,
            "clock": self.clock,
            "case_id": self.case_id,
            "conclusion_lead_id": self.conclusion_lead_id,
            "required_lead_ids": list(self.required_lead_ids),
        }


# CaseBoard is the same state object; the name matches the design spec.
CaseBoard = CellState


def _as_clue(entry):
    if isinstance(entry, Clue):
        return entry
    return Clue(
        id=entry["id"],
        title=entry.get("title", entry["id"]),
        category=entry.get("category", "physical"),
        source=entry.get("source", ""),
        linked_lead_ids=list(entry.get("linked_lead_ids") or []),
    )


def _as_lead(entry):
    if isinstance(entry, Lead):
        return entry
    return Lead(
        id=entry["id"],
        title=entry.get("title", entry["id"]),
        status=entry.get("status", "uninvestigated"),
        required_clue_count=int(entry.get("required_clue_count", 1) or 1),
        prerequisite_clue_ids=list(entry.get("prerequisite_clue_ids") or []),
        covert=bool(entry.get("covert", False)),
        skill_id=entry.get("skill_id", "awareness"),
        clue_on_success=entry.get("clue_on_success"),
        insight_clue_id=entry.get("insight_clue_id"),
    )


def new_cell(data=None, case=None, subtlety=None) -> CellState:
    payload = _investigation_payload(data) if data else {}
    subtlety_cfg = payload.get("subtlety") or {}
    inv_cfg = payload.get("investigation") or {}
    default_subtlety = int(subtlety_cfg.get("default", 50))
    cell = CellState(
        subtlety=_clamp(default_subtlety if subtlety is None else subtlety,
                        int(subtlety_cfg.get("min", 0)), int(subtlety_cfg.get("max", 100))),
        heat=int(inv_cfg.get("default_heat", 0)),
        clock=int(inv_cfg.get("default_clock", 0)),
    )
    template = case if case is not None else payload.get("sample_case")
    if template:
        cell.case_id = template.get("id", "")
        cell.conclusion_lead_id = template.get("conclusion_lead_id", "")
        cell.required_lead_ids = list(template.get("required_lead_ids") or [])
        cell.clue_catalog = [_as_clue(entry) for entry in template.get("clues") or []]
        cell.leads = [_as_lead(entry) for entry in template.get("leads") or []]
    return cell


def cell_from_dict(payload, data=None) -> CellState:
    cell = new_cell(data, case=None, subtlety=payload.get("subtlety"))
    cell.clues = [_as_clue(entry) for entry in payload.get("clues") or []]
    if payload.get("leads") is not None:
        cell.leads = [_as_lead(entry) for entry in payload.get("leads") or []]
    cell.heat_events = [dict(event) for event in payload.get("heat_events") or []]
    cell.heat = int(payload.get("heat", cell.heat) or 0)
    cell.clock = int(payload.get("clock", cell.clock) or 0)
    cell.case_id = payload.get("case_id", cell.case_id)
    cell.conclusion_lead_id = payload.get("conclusion_lead_id", cell.conclusion_lead_id)
    cell.required_lead_ids = list(payload.get("required_lead_ids") or cell.required_lead_ids)
    if payload.get("clue_catalog"):
        cell.clue_catalog = [_as_clue(entry) for entry in payload["clue_catalog"]]
    return cell


def get_subtlety_band(subtlety, data) -> dict:
    payload = _investigation_payload(data)
    cfg = payload["subtlety"]
    score = _clamp(subtlety, int(cfg.get("min", 0)), int(cfg.get("max", 100)))
    for band in cfg["bands"]:
        if band["min"] <= score <= band["max"]:
            return {
                "id": band["id"],
                "label": band["label"],
                "min": band["min"],
                "max": band["max"],
                "covert_modifier": int(band.get("covert_modifier", 0)),
                "requisition_modifier": int(band.get("requisition_modifier", 0)),
                "subtlety": score,
            }
    raise ValueError(f"no Subtlety band covers {score}")


def _log_heat(cell, event_id, delta, reason, heat_delta=0, data=None):
    payload = _investigation_payload(data) if data else {}
    clock_max = int((payload.get("investigation") or {}).get("clock_max", 6))
    cell.heat = max(0, int(cell.heat) + int(heat_delta))
    if heat_delta:
        cell.clock = _clamp(int(cell.clock) + int(heat_delta), 0, clock_max)
    entry = {
        "event_id": event_id,
        "delta": int(delta),
        "reason": reason,
        "heat": cell.heat,
        "clock": cell.clock,
        "subtlety": cell.subtlety,
    }
    cell.heat_events.append(entry)
    return entry


def adjust_subtlety(cell, delta, reason="", data=None) -> dict:
    payload = _investigation_payload(data) if data else {"subtlety": {"min": 0, "max": 100, "bands": []}}
    cfg = payload.get("subtlety") or {}
    lo, hi = int(cfg.get("min", 0)), int(cfg.get("max", 100))
    old = int(cell.subtlety)
    cell.subtlety = _clamp(old + int(delta), lo, hi)
    if data:
        band = get_subtlety_band(cell.subtlety, data)
    else:
        band = {"id": "", "label": "", "covert_modifier": 0, "requisition_modifier": 0}
    _log_heat(cell, "adjust_subtlety", cell.subtlety - old, reason or "adjust_subtlety", 0, data)
    return {
        "old": old,
        "subtlety": cell.subtlety,
        "delta": cell.subtlety - old,
        "band_id": band["id"],
        "band_label": band["label"],
        "covert_modifier": band["covert_modifier"],
        "requisition_modifier": band.get("requisition_modifier", 0),
        "reason": reason,
    }


def apply_subtlety_event(cell, event_id, data) -> dict:
    payload = _investigation_payload(data)
    event = by_id(payload["subtlety"]["events"], event_id, "subtlety event")
    result = adjust_subtlety(cell, int(event["delta"]), event.get("label", event_id), data)
    heat_delta = int(event.get("heat", 0) or 0)
    if heat_delta:
        _log_heat(cell, event_id, int(event["delta"]), event.get("label", event_id), heat_delta, data)
    result["event_id"] = event_id
    result["heat"] = cell.heat
    result["clock"] = cell.clock
    return result


def _lookup_item(item_id, data):
    for piece in data.get("armour", {}).get("armour", []):
        if piece["id"] == item_id:
            return piece, "armour"
    for item in data.get("gear", {}).get("gear", []):
        if item["id"] == item_id:
            return item, "gear"
    raise KeyError(f"unknown item: {item_id!r}")


def _availability_of(item, item_id, data):
    payload = _investigation_payload(data)
    if item.get("availability"):
        return item["availability"]
    mapped = (payload.get("item_availability") or {}).get(item_id)
    if mapped:
        return mapped
    return payload.get("requisition", {}).get("default_availability", "common")


def _talent_bonus(character, data, channel):
    payload = _investigation_payload(data)
    peer = 0
    street = 0
    for entry in payload.get("requisition", {}).get("talent_bonuses") or []:
        if not _owned_talent(character, entry["talent_id"], entry.get("talent_name", entry["talent_id"])):
            continue
        if entry.get("channel") == "official":
            peer += int(entry.get("bonus", 0))
        elif entry.get("channel") == "street":
            street += int(entry.get("bonus", 0))
    if channel == "street":
        return street, peer, street
    # Official Lanternate stores: Peer always; Streetwise still helps source scarce goods.
    return peer + street, peer, street


@dataclass(frozen=True)
class RequisitionResult:
    success: bool
    roll: int
    target: int
    dos: int
    dof: int
    item_id: str
    subtlety_delta: int
    peer_bonus: int
    streetwise_bonus: int = 0
    availability: str = "common"
    availability_modifier: int = 0
    seal_bonus: int = 0
    scrutiny_modifier: int = 0
    craftsmanship_modifier: int = 0
    quantity_modifier: int = 0
    inventory: tuple = ()

    def to_dict(self):
        payload = asdict(self)
        payload["inventory"] = list(self.inventory)
        return payload


def requisition_item(rng, character, item_id, data, cell=None, flash_seal=False, modifier=0,
                     craftsmanship=None, quantity=None, channel="official") -> RequisitionResult:
    ensure_investigation_state(character, data)
    payload = _investigation_payload(data)
    req = payload["requisition"]
    item, _source = _lookup_item(item_id, data)
    availability = _availability_of(item, item_id, data)
    availability_modifier = int(payload["availability_modifiers"][availability])
    craft_key = craftsmanship or req.get("default_craftsmanship", "common")
    qty_key = quantity or req.get("default_quantity", "single")
    craftsmanship_modifier = int(req["craftsmanship"][craft_key])
    quantity_modifier = int(req["quantity"][qty_key])
    talent_total, peer_bonus, streetwise_bonus = _talent_bonus(character, data, channel)
    seal_bonus = int(req["seal_trade"]["influence_bonus"]) if flash_seal else 0
    scrutiny = 0
    subtlety_delta = 0
    if cell is not None:
        band = get_subtlety_band(cell.subtlety, data)
        scrutiny = int(band.get("requisition_modifier", 0))
        if flash_seal:
            trade = req["seal_trade"]
            before = cell.subtlety
            adjust_subtlety(cell, int(trade["subtlety_delta"]), trade.get("label", "flash seal"), data)
            subtlety_delta = cell.subtlety - before
    target = (int(character.influence) + availability_modifier + talent_total + seal_bonus
              + scrutiny + craftsmanship_modifier + quantity_modifier + int(modifier))
    result = roll_test(rng, target)
    if result.success and item_id not in character.inventory:
        character.inventory.append(item_id)
    return RequisitionResult(
        success=result.success,
        roll=result.roll,
        target=target,
        dos=result.degrees_of_success,
        dof=result.degrees_of_failure,
        item_id=item_id,
        subtlety_delta=subtlety_delta,
        peer_bonus=peer_bonus,
        streetwise_bonus=streetwise_bonus,
        availability=availability,
        availability_modifier=availability_modifier,
        seal_bonus=seal_bonus,
        scrutiny_modifier=scrutiny,
        craftsmanship_modifier=craftsmanship_modifier,
        quantity_modifier=quantity_modifier,
        inventory=tuple(character.inventory),
    )


def _catalog_clue(cell, clue_id):
    for entry in cell.clue_catalog:
        if entry.id == clue_id:
            return _as_clue(entry.to_dict())
    for entry in cell.clues:
        if (entry.id if isinstance(entry, Clue) else entry["id"]) == clue_id:
            return _as_clue(entry if isinstance(entry, dict) else entry.to_dict())
    return None


def add_clue(cell, clue) -> dict:
    incoming = _as_clue(clue if isinstance(clue, dict) else clue.to_dict())
    existing_ids = {(c.id if isinstance(c, Clue) else c["id"]) for c in cell.clues}
    added = incoming.id not in existing_ids
    if added:
        cell.clues.append(incoming)
    progress = check_case_progress(cell)
    return {"added": added, "clue": incoming.to_dict(), "progress": progress}


def _discovered_ids(cell):
    return {(c.id if isinstance(c, Clue) else c["id"]) for c in cell.clues}


def check_case_progress(cell) -> dict:
    discovered = _discovered_ids(cell)
    resolved = []
    active = []
    uninvestigated = []
    dead_end = []
    for lead in cell.leads:
        lead_obj = _as_lead(lead if isinstance(lead, dict) else lead.to_dict())
        linked_found = [
            cid for cid in discovered
            if lead_obj.id in ((_catalog_clue(cell, cid) or Clue(cid, cid, "physical")).linked_lead_ids)
        ]
        prereqs_met = all(prereq in discovered for prereq in lead_obj.prerequisite_clue_ids)
        success_clue_found = bool(lead_obj.clue_on_success) and lead_obj.clue_on_success in discovered
        if lead_obj.status != "dead_end" and prereqs_met and (
            len(linked_found) >= lead_obj.required_clue_count
            or (success_clue_found and lead_obj.required_clue_count <= 1)
        ):
            if lead_obj.status != "resolved":
                lead_obj.status = "resolved"
                for i, existing in enumerate(cell.leads):
                    eid = existing.id if isinstance(existing, Lead) else existing["id"]
                    if eid == lead_obj.id:
                        cell.leads[i] = lead_obj
                        break
        status = lead_obj.status
        if status == "resolved":
            resolved.append(lead_obj.id)
        elif status == "dead_end":
            dead_end.append(lead_obj.id)
        elif status == "active":
            active.append(lead_obj.id)
        else:
            uninvestigated.append(lead_obj.id)
    required = list(cell.required_lead_ids) or [lead.id if isinstance(lead, Lead) else lead["id"]
                                                for lead in cell.leads
                                                if (lead.id if isinstance(lead, Lead) else lead["id"]) != cell.conclusion_lead_id]
    required_resolved = all(lead_id in resolved for lead_id in required) if required else False
    conclusion_unlocked = bool(cell.conclusion_lead_id) and required_resolved
    conclusion_resolved = cell.conclusion_lead_id in resolved if cell.conclusion_lead_id else required_resolved
    return {
        "clue_count": len(discovered),
        "clue_ids": sorted(discovered),
        "resolved_leads": resolved,
        "active_leads": active,
        "uninvestigated_leads": uninvestigated,
        "dead_end_leads": dead_end,
        "required_resolved": required_resolved,
        "conclusion_unlocked": conclusion_unlocked,
        "case_complete": conclusion_resolved and required_resolved,
        "heat": cell.heat,
        "clock": cell.clock,
        "subtlety": cell.subtlety,
    }


def _find_lead(cell, lead_id) -> Lead:
    for i, lead in enumerate(cell.leads):
        lead_obj = _as_lead(lead if isinstance(lead, dict) else lead.to_dict())
        if lead_obj.id == lead_id:
            cell.leads[i] = lead_obj
            return lead_obj
    raise KeyError(f"unknown lead: {lead_id!r}")


def _condition_modifier(character, data) -> int:
    if data and "conditions" in data:
        from .conditions import get_condition_test_modifier
        return int(get_condition_test_modifier(character, data))
    return 0


@dataclass(frozen=True)
class InvestigationResult:
    success: bool
    roll: int
    target: int
    dos: int
    dof: int
    lead_id: str
    skill_id: str
    lead_status: str
    clue_id: str | None
    insight_clue_id: str | None
    covert_modifier: int
    condition_modifier: int
    progress: dict

    def to_dict(self):
        return asdict(self)


def investigate_lead(rng, character, cell, lead_id, skill_id, difficulty, data,
                     clue_on_success=None, modifier=0) -> InvestigationResult:
    ensure_investigation_state(character, data)
    lead = _find_lead(cell, lead_id)
    discovered = _discovered_ids(cell)
    if lead.status == "dead_end":
        raise ValueError(f"lead {lead_id!r} is a dead end")
    if any(prereq not in discovered for prereq in lead.prerequisite_clue_ids):
        raise ValueError(f"lead {lead_id!r} is missing prerequisite clues")
    if lead.status == "uninvestigated":
        lead.status = "active"
    skill = by_id(data["skills"]["skills"], skill_id, "skill")
    condition_modifier = _condition_modifier(character, data)
    covert_modifier = 0
    if lead.covert:
        covert_modifier = get_subtlety_band(cell.subtlety, data)["covert_modifier"]
    target = (character.characteristics[skill["characteristic"]]
              + character.skills.get(skill_id, 0)
              - difficulty_penalty(data, difficulty)
              + condition_modifier
              + covert_modifier
              + int(modifier))
    result = roll_test(rng, target)
    clue_id = None
    insight_id = None
    payload = _investigation_payload(data)
    extra_dos = int(payload.get("investigation", {}).get("extra_insight_dos", 2))
    if result.success:
        chosen = clue_on_success or lead.clue_on_success
        if isinstance(chosen, dict):
            add_clue(cell, chosen)
            clue_id = chosen["id"]
        elif chosen:
            catalog = _catalog_clue(cell, chosen)
            add_clue(cell, catalog.to_dict() if catalog else {
                "id": chosen, "title": chosen, "category": "physical",
                "source": lead_id, "linked_lead_ids": [lead_id],
            })
            clue_id = chosen
        if result.degrees_of_success >= extra_dos and lead.insight_clue_id:
            insight = _catalog_clue(cell, lead.insight_clue_id)
            add_clue(cell, insight.to_dict() if insight else {
                "id": lead.insight_clue_id, "title": lead.insight_clue_id,
                "category": "testimony", "source": lead_id, "linked_lead_ids": [lead_id],
            })
            insight_id = lead.insight_clue_id
    else:
        if lead.covert:
            heat_delta = int(payload.get("investigation", {}).get("failed_covert_heat", 1))
            _log_heat(cell, "failed_covert", 0, f"failed covert lead {lead_id}", heat_delta, data)
        if result.degrees_of_failure >= 3:
            lead.status = "dead_end"
    progress = check_case_progress(cell)
    # refresh status after progress resolution
    lead = _find_lead(cell, lead_id)
    return InvestigationResult(
        success=result.success,
        roll=result.roll,
        target=target,
        dos=result.degrees_of_success,
        dof=result.degrees_of_failure,
        lead_id=lead_id,
        skill_id=skill_id,
        lead_status=lead.status,
        clue_id=clue_id,
        insight_clue_id=insight_id,
        covert_modifier=covert_modifier,
        condition_modifier=condition_modifier,
        progress=progress,
    )
