import { inlineFactory, type InlineNode } from "../src/inline/index.js";

export function paymentNodes(
  onActivate: () => void,
  accessibleName: (locale: string) => string = locale => locale === "en" ? "Star" : "Stern",
): InlineNode[] {
  const element = (name: string, children: InlineNode[], extra: object = {}): InlineNode => inlineFactory.element({ name, children, options: {}, occurrence: `payment:${name}`, locale: "en", ...extra });
  return [
    inlineFactory.text("<script>inert</script>"),
    element("rax:link", [inlineFactory.text("Terms")], { binding: { kind: "rax:link", href: "/terms" } }),
    element("rax:action", [inlineFactory.text("Retry")], { binding: { kind: "rax:action", onActivate } }),
    element("rax:icon", [], { standalone: true, binding: { kind: "rax:icon", asset: "★", decorative: false, accessibleName } }),
    element("shop:badge", [inlineFactory.text("Available")], { options: { tone: "positive" } }),
  ];
}
