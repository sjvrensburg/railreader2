# Film 2: notes and highlights. Attention Is All You Need (Vaswani et al., 2017, arXiv:1706.03762).
#
# A practised reader marking up a paper: zoom in on the abstract to a comfortable reading size
# (browse mode, below the rail threshold, where annotating happens), press 1 for the highlighter and
# drag over the key claim, Escape back to browsing, double-click the highlight to comment on it, then
# open the Comments pane to see the note listed with its author. Notes are saved into the PDF itself.
#
# Coordinates are for the 1920x1080 session at UI scale 2.25 after 9 notches at (960, 640): about
# 247%, the abstract filling the middle of the frame. The comment dialog sizes itself from the UI
# font (945x586 at 2.25) and stands at the top (see openbox-rc.xml), ending just above the highlight;
# its OK is at OK_AT. The side
# panel opens 220 wide (not remembered between runs), its splitter at x=223; the reader widens it.
# The note's popup is shown while the dialog has just closed, with the pane shut: with the pane open
# the page is wider than the view, and the popup (drawn right of the highlight) would be cut off.
DURATION=${RR_DEMO_DURATION:-38}
OK_AT=${OK_AT:-"1247 547"}   # the dialog's OK button

take() {
  pause 1.5
  step open;      shot fit
  step zoom;      ptr_to 960 640 900; pause 0.4; zoom_wheel up 9 1100; pause 1.2; shot zoomed
  step tool;      ptr_to 690 600 700; pause 0.3; key 1; pause 0.8
  step highlight; drag 697 602 925 629 1500; pause 1.0; shot highlight
  step browse;    key Escape; pause 0.8
  step comment;   ptr_to 1000 604 500; pause 0.4; dblclick; pause 1.2
                  typing "The core claim: attention alone, no recurrence."; pause 0.8; shot typed
                  click_at $OK_AT 600; pause 1.5; shot commented
  step done;      click_at 1560 450 700; pause 1.2   # click off the note: it folds to its glyph
  step pane;      click_at 205 20 900; pause 0.6; ptr_to 248 380 500; pause 0.5
                  ptr_to 560 384 300; ptr_to 652 580 400; pause 0.3; click; pause 1.2
  step widen;     drag 223 700 560 700 900; pause 0.4   # the pane opens 220 wide: make room
  step widened;   pause 1.1; shot pane; ptr_to 1500 980 900; pause 3
  step end
}
