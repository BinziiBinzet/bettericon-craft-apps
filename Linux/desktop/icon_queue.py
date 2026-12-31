"""The icons chosen on the Launcher's tiles, and the apps' own ones asked back there, on their way to the menu entries: which comes when,
which takes the place of another, and what is said of them. BetterIcon (bettericon.py) makes the changes, beside its window."""
from dataclasses import dataclass, field

# What goes on, also with more behind it, and what the window says while something waits for all of them.
CHANGING, CHANGING_MORE = "Changing the icon of {0}…", "Changing the icon of {0}, then {1} more…"
FINISHING = "Finishing your icon changes…"
# What came of several. One has a sentence of its own (IconChange.said).
CHOSEN, OWN = "{0} apps now have the icons you chose.", "{0} apps have their own icons back."


@dataclass(eq=False)
class IconChange:
    """An icon that was chosen for an app on its tile, or its own one that was asked back there."""
    craft: str
    name: str
    # Whether it is the app's own icon. Else picture is BetterIcon's copy of the chosen image, once that has been read, and file is the
    # name of the file it came from.
    own: bool = False
    picture: object = None
    file: str = ""
    # Why nothing came of it, or ''.
    trouble: str = ""
    # It was tried once, alone or with others, and comes by itself now.
    alone: bool = False
    # What came of it: whether the app has the icon, that in a sentence, and which of its entries changed and which stayed (BetterIcon.reviewed).
    changed: bool = False
    said: str = ""
    groups: list = field(default_factory=list)

    @property
    def ready(self):
        return self.own or self.picture is not None or self.trouble != ""

    @property
    def shows(self):
        """Whether the app's tiles show it. An image that can't be used changes none."""
        return self.ready and not self.trouble


class IconQueue:
    """The changes in their order: those that wait, those of the step that is under way, and those that are over until they are told. Only the
    main thread uses it."""

    def __init__(self):
        self.clear()

    def clear(self):
        self.waiting, self.now, self.over = [], [], []
        # What the steps leave to those after them and to the end: the pack that the chosen icons go into, by its ID, once the first of them
        # is saved there, its name where it was made for them, and why the desktop database isn't up to date, or ''.
        self.pack, self.made, self.problem = None, "", ""

    def __bool__(self):
        """Whether anything is still to be changed."""
        return bool(self.waiting or self.now)

    def add(self, change):
        self.waiting.append(change)
        self.place(change)

    def place(self, change):
        """A change whose image has been read takes the place of an older one for the same app that hasn't begun: that one is never made. An
        image that can't be used leaves it there."""
        if not change.shows or change not in self.waiting:
            return
        older = [one for one in self.waiting[:self.waiting.index(change)] if one.craft == change.craft]
        if older:
            at = self.waiting.index(older[0])
            self.waiting[at:] = [change, *(one for one in self.waiting[at:] if one is not change and one not in older)]

    def shown(self, craft):
        """The change an app's tiles show before its entries have it: the newest one, or None."""
        return next((one for one in reversed(self.now + self.waiting) if one.shows and one.craft == craft), None)

    def step(self):
        """The changes to make next, which are under way from here on. What waits is made together where that gives the same end: all the chosen
        icons, or all the apps' own ones. None while a step is under way or the first image is still being read."""
        while not self.now and self.waiting and self.waiting[0].trouble:
            # There is nothing to do for an image that can't be used but to say so, in its turn.
            self._end([self.waiting.pop(0)])
        if self.now or not self.waiting or not self.waiting[0].ready:
            return []
        first = self.waiting[0]
        self.now = [first] if first.alone else [one for one in self.waiting if one.shows and not one.alone and one.own == first.own]
        self.waiting = [one for one in self.waiting if one not in self.now]
        return self.now

    def ended(self, trouble=""):
        """The step is over. After trouble its changes come once more, each by itself, so that what is wrong with one costs only its own app.
        A change that a newer one of its app has followed doesn't."""
        step, self.now = self.now, []
        if trouble:
            for one in step:
                one.trouble = trouble if one.alone else ""
            again, newer = [one for one in step if not one.trouble], {one.craft for one in self.waiting if one.shows}
            for one in again:
                one.alone = True
            self.waiting[:0] = [one for one in again if one.craft not in newer]
            step = [one for one in step if one.trouble]
        self._end(step)

    def _end(self, step):
        """Of an app the last word counts. What went wrong after an icon was changed doesn't undo that."""
        done = {one.craft for one in step if not one.trouble}
        failed = {one.craft for one in step if one.trouble}
        self.over = [one for one in self.over if one.craft not in done and not (one.trouble and one.craft in failed)] + step

    def words(self):
        """What goes on, or ''. A step names its first app."""
        changes = self.now + self.waiting
        if len(changes) < 2:
            return CHANGING.format(changes[0].name) if changes else ""
        return CHANGING_MORE.format(changes[0].name, len(changes) - 1)

    def said(self):
        """What came of the changes, in as few sentences as tell it, or ''."""
        told = []
        for own, several in ((False, CHOSEN), (True, OWN)):
            mine = [one for one in self.over if one.own == own and not one.trouble]
            changed = [one for one in mine if one.changed]
            told += [several.format(len(changed))] if len(changed) > 1 else [one.said for one in changed]
            told += [one.said for one in mine if not one.changed]
        return " ".join(filter(None, told))

    def wrong(self):
        """What went wrong, by app, or ''. Apps with the same cause share its sentence."""
        causes = {}
        for one in self.over:
            if one.trouble:
                causes.setdefault(one.trouble, []).append(one.name)
        return " ".join(f"{', '.join(names)}: {cause}" + ("" if cause[-1] in ".!?" else ".") for cause, names in causes.items())
